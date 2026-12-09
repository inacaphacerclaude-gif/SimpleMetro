using System.Collections.Generic;
using UnityEngine;

public sealed class BuscadorRutasFerroviarias
{
    private sealed class ProyeccionEstacion
    {
        public BloqueVia Bloque;
        public float Distancia;
    }

    private sealed class EstadoBusquedaBloques
    {
        public BloqueVia Bloque;
        public int Sentido;
        public float DistanciaEntrada;
        public float Costo;
        public ProyeccionEstacion Origen;
        public EstadoBusquedaBloques Anterior;
    }

    private struct TramoRecorrido
    {
        public TramoVia Tramo;
        public bool HaciaFin;
        public float InicioMetros;
        public float FinMetros;

        public TramoRecorrido(TramoVia tramo, bool haciaFin, float inicioMetros, float finMetros)
        {
            Tramo = tramo;
            HaciaFin = haciaFin;
            InicioMetros = inicioMetros;
            FinMetros = finMetros;
        }
    }

    private sealed class RutaParcial
    {
        public TramoVia Tramo;
        public bool HaciaFin;
        public float InicioTramoMetros;
        public List<Vector3> CaminoIda;
        public List<TramoRecorrido> Tramos;
        public HashSet<(TramoVia tramo, bool haciaFin)> Recorridos;
        public List<float> PuntosInversionMarcha;
        public int PuntosTramoActualCount;
        public bool TodoViaDoble;
        public int Saltos;
    }

    private readonly ConstructorVias constructorVias;
    private readonly GestorRedBloques gestorRedBloques;
    private bool rebaseInsuficiente;

    public BuscadorRutasFerroviarias(
        ConstructorVias constructorVias,
        GestorRedBloques gestorRedBloques)
    {
        this.constructorVias = constructorVias;
        this.gestorRedBloques = gestorRedBloques;
    }

    public bool BuscarRuta(
        Estacion origen,
        Estacion destino,
        out List<Vector3> puntosRuta,
        out List<string> bloquesRutaIds,
        out List<Vector3> puntosRutaInversa,
        out List<string> bloquesRutaIdsInversa,
        out List<float> puntosInversionMarcha,
        out string motivoError,
        float longitudConvoyMetros = 115f)
    {
        puntosRuta = new List<Vector3>();
        bloquesRutaIds = new List<string>();
        puntosRutaInversa = new List<Vector3>();
        bloquesRutaIdsInversa = new List<string>();
        puntosInversionMarcha = new List<float>();
        rebaseInsuficiente = false;
        motivoError = "No hay rieles conectando estas estaciones.";

        if (origen == null || destino == null ||
            origen.tramoAsociado == null || destino.tramoAsociado == null)
            return false;
        if (constructorVias == null || gestorRedBloques == null)
        {
            motivoError = "No se encontró el gestor de vías o de bloques.";
            return false;
        }

        if (BuscarRutaPorBloques(
            origen,
            destino,
            out puntosRuta,
            out bloquesRutaIds,
            out puntosRutaInversa,
            out bloquesRutaIdsInversa,
            out puntosInversionMarcha,
            out motivoError,
            longitudConvoyMetros))
            return true;

        if (rebaseInsuficiente)
            return false;

        puntosRuta.Clear();
        bloquesRutaIds.Clear();
        puntosRutaInversa.Clear();
        bloquesRutaIdsInversa.Clear();
        puntosInversionMarcha.Clear();
        motivoError = "No hay rieles conectando estas estaciones.";
        Queue<RutaParcial> cola = new Queue<RutaParcial>();
        bool hayRutaInicial = false;
        if (IntentarCrearRutaInicial(origen, true, out RutaParcial rutaInicial))
        {
            cola.Enqueue(rutaInicial);
            hayRutaInicial = true;
        }
        if (IntentarCrearRutaInicial(origen, false, out RutaParcial rutaInicialInversa))
        {
            cola.Enqueue(rutaInicialInversa);
            hayRutaInicial = true;
        }
        if (!hayRutaInicial)
        {
            motivoError = "La estación de origen no está proyectada sobre su vía.";
            return false;
        }

        while (cola.Count > 0)
        {
            RutaParcial actual = cola.Dequeue();
            if (actual.Tramo == destino.tramoAsociado &&
                IntentarObtenerDistanciaEstacion(destino, actual.HaciaFin, out float distanciaDestino) &&
                distanciaDestino >= actual.InicioTramoMetros - 0.01f)
            {
                RutaParcial rutaCompletada = RecortarRutaParcial(actual, distanciaDestino);
                return CompletarRuta(
                    rutaCompletada,
                    out puntosRuta,
                    out bloquesRutaIds,
                    out puntosRutaInversa,
                    out bloquesRutaIdsInversa,
                    out puntosInversionMarcha,
                    out motivoError);
            }

            ExplorarDesvios(actual, cola);
            ExplorarTramosConectados(actual, cola);
        }

        if (rebaseInsuficiente)
            motivoError = "BLOQUEADO: Vía insuficiente tras el desvío para invertir el convoy";
        return false;
    }

    private bool BuscarRutaPorBloques(
        Estacion origen,
        Estacion destino,
        out List<Vector3> puntosRuta,
        out List<string> bloquesRutaIds,
        out List<Vector3> puntosRutaInversa,
        out List<string> bloquesRutaIdsInversa,
        out List<float> puntosInversionMarcha,
        out string motivoError,
        float longitudConvoyMetros)
    {
        puntosRuta = new List<Vector3>();
        bloquesRutaIds = new List<string>();
        puntosRutaInversa = new List<Vector3>();
        bloquesRutaIdsInversa = new List<string>();
        puntosInversionMarcha = new List<float>();
        motivoError = "No hay bloques conectando estas estaciones.";

        List<ProyeccionEstacion> origenes = ObtenerProyeccionesEstacion(origen);
        List<ProyeccionEstacion> destinos = ObtenerProyeccionesEstacion(destino);
        if (origenes.Count == 0 || destinos.Count == 0)
        {
            motivoError = "Una estación no está proyectada sobre sus bloques de vía.";
            return false;
        }

        Dictionary<string, ProyeccionEstacion> destinosPorBloque =
            new Dictionary<string, ProyeccionEstacion>();
        for (int i = 0; i < destinos.Count; i++)
            destinosPorBloque[destinos[i].Bloque.Id] = destinos[i];

        List<EstadoBusquedaBloques> abiertos = new List<EstadoBusquedaBloques>();
        Dictionary<string, float> mejorCosto = new Dictionary<string, float>();
        for (int i = 0; i < origenes.Count; i++)
        {
            ProyeccionEstacion proyeccion = origenes[i];
            for (int sentido = -1; sentido <= 1; sentido += 2)
            {
                EstadoBusquedaBloques estado = new EstadoBusquedaBloques
                {
                    Bloque = proyeccion.Bloque,
                    Sentido = sentido,
                    DistanciaEntrada = proyeccion.Distancia,
                    Costo = ObtenerCostoBloque(proyeccion.Bloque, sentido),
                    Origen = proyeccion
                };
                string clave = CrearClaveEstado(estado.Bloque.Id, sentido);
                if (!mejorCosto.TryGetValue(clave, out float costoExistente) ||
                    estado.Costo < costoExistente)
                {
                    mejorCosto[clave] = estado.Costo;
                    abiertos.Add(estado);
                }
            }
        }

        EstadoBusquedaBloques estadoFinal = null;
        ProyeccionEstacion proyeccionDestinoFinal = null;
        while (abiertos.Count > 0)
        {
            int indiceMejor = 0;
            for (int i = 1; i < abiertos.Count; i++)
            {
                if (abiertos[i].Costo < abiertos[indiceMejor].Costo)
                    indiceMejor = i;
            }

            EstadoBusquedaBloques actual = abiertos[indiceMejor];
            abiertos.RemoveAt(indiceMejor);
            string claveActual = CrearClaveEstado(actual.Bloque.Id, actual.Sentido);
            if (mejorCosto.TryGetValue(claveActual, out float costoActual) &&
                actual.Costo > costoActual + 0.0001f)
                continue;

            if (destinosPorBloque.TryGetValue(actual.Bloque.Id, out ProyeccionEstacion proyeccionDestino) &&
                EsDestinoAlcanzable(actual, proyeccionDestino))
            {
                estadoFinal = actual;
                proyeccionDestinoFinal = proyeccionDestino;
                break;
            }

            foreach (BloqueVia vecino in ObtenerVecinos(actual.Bloque))
            {
                if (vecino == null || !IntentarObtenerSentidoEntrada(
                        actual.Bloque,
                        actual.Sentido,
                        vecino,
                        out int sentidoVecino))
                    continue;

                float nuevoCosto = actual.Costo + ObtenerCostoBloque(vecino, sentidoVecino);
                string claveVecino = CrearClaveEstado(vecino.Id, sentidoVecino);
                if (mejorCosto.TryGetValue(claveVecino, out float costoVecino) &&
                    nuevoCosto >= costoVecino - 0.0001f)
                    continue;

                mejorCosto[claveVecino] = nuevoCosto;
                abiertos.Add(new EstadoBusquedaBloques
                {
                    Bloque = vecino,
                    Sentido = sentidoVecino,
                    DistanciaEntrada = sentidoVecino > 0 ? 0f : vecino.LongitudMetros,
                    Costo = nuevoCosto,
                    Origen = actual.Origen,
                    Anterior = actual
                });
            }
        }

        if (estadoFinal == null || proyeccionDestinoFinal == null)
            return false;

        List<EstadoBusquedaBloques> secuencia = new List<EstadoBusquedaBloques>();
        for (EstadoBusquedaBloques estado = estadoFinal; estado != null; estado = estado.Anterior)
            secuencia.Add(estado);
        secuencia.Reverse();

        for (int i = 0; i < secuencia.Count; i++)
        {
            EstadoBusquedaBloques estado = secuencia[i];
            if (i > 0)
            {
                EstadoBusquedaBloques anterior = secuencia[i - 1];
                Vector3 direccionSalida = ObtenerDireccionSalida(anterior);
                Vector3 direccionEntrada = ObtenerDireccionEntrada(estado);
                if (Vector3.Dot(direccionSalida, direccionEntrada) < -0.2f)
                {
                    if (!IntentarCrearRebase(
                            anterior,
                            estado,
                            Mathf.Max(0.1f, longitudConvoyMetros),
                            out List<Vector3> puntosRebase,
                            out List<string> bloquesRebase))
                    {
                        rebaseInsuficiente = true;
                        motivoError = "BLOQUEADO: Vía insuficiente tras el desvío para invertir el convoy";
                        return false;
                    }

                    for (int j = 1; j < puntosRebase.Count; j++)
                        AgregarPuntoRuta(puntosRuta, puntosRebase[j]);
                    puntosInversionMarcha.Add(CalcularLongitud(puntosRuta));
                    for (int j = puntosRebase.Count - 2; j >= 0; j--)
                        AgregarPuntoRuta(puntosRuta, puntosRebase[j]);

                    bloquesRutaIds.AddRange(bloquesRebase);
                    for (int j = bloquesRebase.Count - 1; j >= 0; j--)
                        bloquesRutaIds.Add(bloquesRebase[j]);
                }
            }

            List<Vector3> puntosOrientados = ObtenerPuntosOrientados(estado.Bloque, estado.Sentido);
            float inicio = i == 0 ? ObtenerDistanciaOrientada(
                estado.Bloque,
                estado.Sentido,
                estado.Origen.Distancia) : 0f;
            float fin = i == secuencia.Count - 1
                ? ObtenerDistanciaOrientada(
                    estado.Bloque,
                    estado.Sentido,
                    proyeccionDestinoFinal.Distancia)
                : estado.Bloque.LongitudMetros;

            List<Vector3> segmento = ObtenerSeccionPolilinea(puntosOrientados, inicio, fin);
            for (int j = 0; j < segmento.Count; j++)
                AgregarPuntoRuta(puntosRuta, segmento[j]);
            bloquesRutaIds.Add(estado.Bloque.Id);
        }

        if (puntosRuta.Count < 2)
        {
            motivoError = "La ruta entre las estaciones no tiene longitud suficiente.";
            return false;
        }

        puntosRutaInversa = new List<Vector3>(puntosRuta);
        puntosRutaInversa.Reverse();
        bloquesRutaIdsInversa = new List<string>(bloquesRutaIds);
        bloquesRutaIdsInversa.Reverse();
        return true;
    }

    private bool IntentarCrearRebase(
        EstadoBusquedaBloques estadoAnterior,
        EstadoBusquedaBloques estadoSiguiente,
        float longitudNecesaria,
        out List<Vector3> puntosRebase,
        out List<string> bloquesRebase)
    {
        puntosRebase = new List<Vector3>();
        bloquesRebase = new List<string>();
        Vector3 direccionReferencia = ObtenerDireccionSalida(estadoAnterior);
        Vector3 puntoInicio = estadoAnterior.Sentido > 0
            ? estadoAnterior.Bloque.PuntosCentro[estadoAnterior.Bloque.PuntosCentro.Count - 1]
            : estadoAnterior.Bloque.PuntosCentro[0];
        puntosRebase.Add(puntoInicio);

        BloqueVia bloqueAnterior = estadoAnterior.Bloque;
        int sentidoAnterior = estadoAnterior.Sentido;
        HashSet<string> visitados = new HashSet<string>();
        float longitud = 0f;
        for (int paso = 0; paso < 128 && longitud < longitudNecesaria; paso++)
        {
            BloqueVia siguiente = null;
            int sentidoSiguiente = 0;
            float mejorAlineacion = 0.8f;
            foreach (BloqueVia candidato in ObtenerVecinos(bloqueAnterior))
            {
                if (candidato == null ||
                    candidato == estadoSiguiente.Bloque ||
                    candidato.Estado == EstadoBloque.Averiado ||
                    visitados.Contains(candidato.Id) ||
                    !IntentarObtenerSentidoEntrada(
                        bloqueAnterior,
                        sentidoAnterior,
                        candidato,
                        out int sentidoCandidato))
                    continue;

                Vector3 direccionCandidato = ObtenerDireccionEntrada(candidato, sentidoCandidato);
                float alineacion = Vector3.Dot(direccionReferencia, direccionCandidato);
                if (alineacion > mejorAlineacion)
                {
                    mejorAlineacion = alineacion;
                    siguiente = candidato;
                    sentidoSiguiente = sentidoCandidato;
                }
            }

            if (siguiente == null)
                return false;

            visitados.Add(siguiente.Id);
            List<Vector3> puntosOrientados = ObtenerPuntosOrientados(siguiente, sentidoSiguiente);
            bloquesRebase.Add(siguiente.Id);
            for (int i = 1; i < puntosOrientados.Count; i++)
            {
                Vector3 anterior = puntosRebase[puntosRebase.Count - 1];
                Vector3 punto = puntosOrientados[i];
                float longitudSegmento = Vector3.Distance(anterior, punto);
                if (longitud + longitudSegmento >= longitudNecesaria)
                {
                    float restante = longitudNecesaria - longitud;
                    if (longitudSegmento > 0f)
                        punto = Vector3.Lerp(anterior, punto, restante / longitudSegmento);
                    AgregarPuntoRuta(puntosRebase, punto);
                    longitud = longitudNecesaria;
                    break;
                }

                AgregarPuntoRuta(puntosRebase, punto);
                longitud += longitudSegmento;
            }

            bloqueAnterior = siguiente;
            sentidoAnterior = sentidoSiguiente;
        }

        return longitud >= longitudNecesaria && puntosRebase.Count >= 2;
    }

    private static Vector3 ObtenerDireccionSalida(EstadoBusquedaBloques estado)
    {
        List<Vector3> puntos = ObtenerPuntosOrientados(estado.Bloque, estado.Sentido);
        return ObtenerDireccionNoNula(puntos, true);
    }

    private static Vector3 ObtenerDireccionEntrada(EstadoBusquedaBloques estado)
    {
        return ObtenerDireccionEntrada(estado.Bloque, estado.Sentido);
    }

    private static Vector3 ObtenerDireccionEntrada(BloqueVia bloque, int sentido)
    {
        return ObtenerDireccionNoNula(ObtenerPuntosOrientados(bloque, sentido), false);
    }

    private static Vector3 ObtenerDireccionNoNula(List<Vector3> puntos, bool desdeFinal)
    {
        if (puntos == null || puntos.Count < 2)
            return Vector3.zero;

        if (desdeFinal)
        {
            for (int i = puntos.Count - 1; i > 0; i--)
            {
                Vector3 direccion = puntos[i] - puntos[i - 1];
                if (direccion.sqrMagnitude > 0.0001f)
                    return direccion.normalized;
            }
        }
        else
        {
            for (int i = 0; i < puntos.Count - 1; i++)
            {
                Vector3 direccion = puntos[i + 1] - puntos[i];
                if (direccion.sqrMagnitude > 0.0001f)
                    return direccion.normalized;
            }
        }

        return Vector3.zero;
    }

    private List<ProyeccionEstacion> ObtenerProyeccionesEstacion(Estacion estacion)
    {
        HashSet<string> idsTramo = new HashSet<string>();
        idsTramo.Add(estacion.tramoAsociado.ObtenerIdRedBloques());
        if (estacion.tramoAsociado.tipoVia == TipoVia.ViaDoble)
            idsTramo.Add(estacion.tramoAsociado.ObtenerIdRedBloques(true));

        List<ProyeccionEstacion> resultado = new List<ProyeccionEstacion>();
        foreach (BloqueVia bloque in gestorRedBloques.BloquesPorId.Values)
        {
            if (!idsTramo.Contains(bloque.TramoOrigenId) ||
                !estacion.ObtenerProyeccionEnCarril(
                    bloque.PuntosCentro,
                out _,
                    out float distancia))
                continue;

            resultado.Add(new ProyeccionEstacion
            {
                Bloque = bloque,
                Distancia = distancia
            });
        }
        return resultado;
    }

    private static bool EsDestinoAlcanzable(
        EstadoBusquedaBloques estado,
        ProyeccionEstacion destino)
    {
        float entrada = ObtenerDistanciaOrientada(
            estado.Bloque,
            estado.Sentido,
            estado.DistanciaEntrada);
        float final = ObtenerDistanciaOrientada(
            estado.Bloque,
            estado.Sentido,
            destino.Distancia);
        return final >= entrada - 0.01f;
    }

    private static float ObtenerDistanciaOrientada(
        BloqueVia bloque,
        int sentido,
        float distancia)
    {
        return sentido > 0 ? distancia : bloque.LongitudMetros - distancia;
    }

    private static IEnumerable<BloqueVia> ObtenerVecinos(BloqueVia bloque)
    {
        HashSet<BloqueVia> vecinos = new HashSet<BloqueVia>();
        foreach (BloqueVia siguiente in bloque.BloquesSiguientes)
            if (siguiente != null) vecinos.Add(siguiente);
        foreach (BloqueVia anterior in bloque.BloquesAnteriores)
            if (anterior != null) vecinos.Add(anterior);
        return vecinos;
    }

    private static bool IntentarObtenerSentidoEntrada(
        BloqueVia actual,
        int sentidoActual,
        BloqueVia vecino,
        out int sentidoVecino)
    {
        Vector3 puntoSalida = sentidoActual > 0
            ? actual.PuntosCentro[actual.PuntosCentro.Count - 1]
            : actual.PuntosCentro[0];
        float distanciaInicio = Vector3.Distance(puntoSalida, vecino.PuntosCentro[0]);
        float distanciaFin = Vector3.Distance(
            puntoSalida,
            vecino.PuntosCentro[vecino.PuntosCentro.Count - 1]);
        const float toleranciaConexion = 0.75f;
        if (distanciaInicio <= toleranciaConexion && distanciaInicio <= distanciaFin)
        {
            sentidoVecino = 1;
            return true;
        }
        if (distanciaFin <= toleranciaConexion)
        {
            sentidoVecino = -1;
            return true;
        }

        sentidoVecino = 0;
        return false;
    }

    private static float ObtenerCostoBloque(BloqueVia bloque, int sentido)
    {
        return bloque.SentidoPreferente == 0 || bloque.SentidoPreferente == sentido
            ? 1f
            : 2.5f;
    }

    private static string CrearClaveEstado(string idBloque, int sentido)
    {
        return idBloque + (sentido > 0 ? "|+" : "|-");
    }

    private static List<Vector3> ObtenerPuntosOrientados(BloqueVia bloque, int sentido)
    {
        List<Vector3> puntos = new List<Vector3>(bloque.PuntosCentro);
        if (sentido < 0)
            puntos.Reverse();
        return puntos;
    }

    private bool IntentarCrearRutaInicial(
        Estacion origen,
        bool haciaFin,
        out RutaParcial ruta)
    {
        ruta = null;
        TramoVia tramo = origen.tramoAsociado;
        List<Vector3> puntos = ObtenerPuntosOrientados(tramo, haciaFin);
        if (puntos.Count < 2 ||
            !IntentarObtenerDistanciaEstacion(origen, haciaFin, out float inicio))
            return false;

        float longitud = CalcularLongitud(puntos);
        List<Vector3> segmento = ObtenerSeccionPolilinea(puntos, inicio, longitud);
        HashSet<(TramoVia tramo, bool haciaFin)> recorridos =
            new HashSet<(TramoVia tramo, bool haciaFin)> { (tramo, haciaFin) };
        ruta = new RutaParcial
        {
            Tramo = tramo,
            HaciaFin = haciaFin,
            InicioTramoMetros = inicio,
            CaminoIda = segmento,
            Tramos = new List<TramoRecorrido>
            {
                new TramoRecorrido(tramo, haciaFin, inicio, longitud)
            },
            PuntosInversionMarcha = new List<float>(),
            Recorridos = recorridos,
            PuntosTramoActualCount = segmento.Count,
            TodoViaDoble = tramo.tipoVia == TipoVia.ViaDoble,
            Saltos = 0
        };
        return true;
    }

    private static bool IntentarObtenerDistanciaEstacion(
        Estacion estacion,
        bool haciaFin,
        out float distancia)
    {
        List<Vector3> puntos = ObtenerPuntosOrientados(estacion.tramoAsociado, haciaFin);
        return estacion.ObtenerProyeccionEnCarril(puntos, out _, out distancia);
    }

    private static float CalcularLongitud(List<Vector3> puntos)
    {
        float longitud = 0f;
        for (int i = 1; i < puntos.Count; i++)
            longitud += Vector3.Distance(puntos[i - 1], puntos[i]);
        return longitud;
    }

    private static List<Vector3> ObtenerSeccionPolilinea(
        List<Vector3> puntos,
        float distanciaInicio,
        float distanciaFin)
    {
        List<Vector3> resultado = new List<Vector3>();
        if (puntos == null || puntos.Count < 2)
            return resultado;

        float[] distancias = new float[puntos.Count];
        for (int i = 1; i < puntos.Count; i++)
            distancias[i] = distancias[i - 1] + Vector3.Distance(puntos[i - 1], puntos[i]);

        float inicio = Mathf.Clamp(distanciaInicio, 0f, distancias[distancias.Length - 1]);
        float fin = Mathf.Clamp(distanciaFin, inicio, distancias[distancias.Length - 1]);
        AgregarPuntoRuta(resultado, PuntoEnDistancia(puntos, distancias, inicio));
        for (int i = 1; i < puntos.Count - 1; i++)
        {
            if (distancias[i] > inicio && distancias[i] < fin)
                AgregarPuntoRuta(resultado, puntos[i]);
        }
        AgregarPuntoRuta(resultado, PuntoEnDistancia(puntos, distancias, fin));
        return resultado;
    }

    private static Vector3 PuntoEnDistancia(List<Vector3> puntos, float[] distancias, float distancia)
    {
        for (int i = 1; i < puntos.Count; i++)
        {
            float longitud = distancias[i] - distancias[i - 1];
            if (longitud <= 0.0001f || distancia > distancias[i])
                continue;

            float proporcion = Mathf.Clamp01((distancia - distancias[i - 1]) / longitud);
            return Vector3.Lerp(puntos[i - 1], puntos[i], proporcion);
        }

        return puntos[puntos.Count - 1];
    }

    private static RutaParcial RecortarRutaParcial(RutaParcial ruta, float distanciaFin)
    {
        List<Vector3> puntos = new List<Vector3>(ruta.CaminoIda);
        int inicioSegmento = Mathf.Max(0, puntos.Count - ruta.PuntosTramoActualCount);
        puntos.RemoveRange(inicioSegmento, puntos.Count - inicioSegmento);
        List<Vector3> puntosTramo = ObtenerSeccionPolilinea(
            ObtenerPuntosOrientados(ruta.Tramo, ruta.HaciaFin),
            ruta.InicioTramoMetros,
            distanciaFin);
        int inicioNuevoSegmento = puntos.Count;
        for (int i = 0; i < puntosTramo.Count; i++)
            AgregarPuntoRuta(puntos, puntosTramo[i]);

        List<TramoRecorrido> tramos = new List<TramoRecorrido>(ruta.Tramos);
        TramoRecorrido ultimo = tramos[tramos.Count - 1];
        ultimo.FinMetros = distanciaFin;
        tramos[tramos.Count - 1] = ultimo;
        return new RutaParcial
        {
            Tramo = ruta.Tramo,
            HaciaFin = ruta.HaciaFin,
            InicioTramoMetros = ruta.InicioTramoMetros,
            CaminoIda = puntos,
            Tramos = tramos,
            Recorridos = new HashSet<(TramoVia tramo, bool haciaFin)>(ruta.Recorridos),
            PuntosInversionMarcha = new List<float>(ruta.PuntosInversionMarcha),
            PuntosTramoActualCount = puntos.Count - inicioNuevoSegmento,
            TodoViaDoble = ruta.TodoViaDoble,
            Saltos = ruta.Saltos
        };
    }

    private bool CompletarRuta(
        RutaParcial ruta,
        out List<Vector3> puntosRuta,
        out List<string> bloquesRutaIds,
        out List<Vector3> puntosRutaInversa,
        out List<string> bloquesRutaIdsInversa,
        out List<float> puntosInversionMarcha,
        out string motivoError)
    {
        puntosRuta = new List<Vector3>(ruta.CaminoIda);
        puntosRutaInversa = new List<Vector3>();
        bloquesRutaIds = new List<string>();
        bloquesRutaIdsInversa = new List<string>();
        puntosInversionMarcha = new List<float>(ruta.PuntosInversionMarcha);

        if (ruta.TodoViaDoble)
            puntosRutaInversa = ConstruirRutaInversa(ruta.Tramos);

        AplicarRutasCrucesConectados(puntosRuta);
        AplicarRutasCrucesConectados(puntosRutaInversa);
        if (puntosRuta.Count < 2 ||
            !ObtenerIdsBloques(ruta.Tramos, false, bloquesRutaIds))
        {
            motivoError = "La ruta no tiene geometría o cantones registrados.";
            return false;
        }

        if (puntosRutaInversa.Count >= 2 &&
            !ObtenerIdsBloques(ruta.Tramos, true, bloquesRutaIdsInversa))
        {
            motivoError = "La ruta inversa no tiene cantones registrados.";
            return false;
        }

        motivoError = "";
        return true;
    }

    private bool ObtenerIdsBloques(
        List<TramoRecorrido> tramos,
        bool inversa,
        List<string> resultado)
    {
        int inicio = inversa ? tramos.Count - 1 : 0;
        int fin = inversa ? -1 : tramos.Count;
        int paso = inversa ? -1 : 1;
        for (int i = inicio; i != fin; i += paso)
        {
            TramoRecorrido tramoRecorrido = tramos[i];
            bool haciaFin = inversa ? !tramoRecorrido.HaciaFin : tramoRecorrido.HaciaFin;
            string idTramo = tramoRecorrido.Tramo.ObtenerIdRedBloques(!haciaFin);
            if (!gestorRedBloques.BloquesPorTramo.TryGetValue(idTramo, out List<string> idsTramo))
                return false;

            float longitudTramo = CalcularLongitud(ObtenerPuntosOrientados(
                tramoRecorrido.Tramo,
                tramoRecorrido.HaciaFin));
            float inicioMetrosOrigen = inversa
                ? longitudTramo - tramoRecorrido.FinMetros
                : tramoRecorrido.InicioMetros;
            float finMetrosOrigen = inversa
                ? longitudTramo - tramoRecorrido.InicioMetros
                : tramoRecorrido.FinMetros;
            List<string> idsOrdenados = new List<string>(idsTramo);
            if (!haciaFin)
                idsOrdenados.Reverse();

            float longitudBloques = 0f;
            for (int j = 0; j < idsOrdenados.Count; j++)
            {
                BloqueVia bloque = gestorRedBloques.ObtenerBloque(idsOrdenados[j]);
                if (bloque == null)
                    return false;
                longitudBloques += bloque.LongitudMetros;
            }
            float factorEscala = longitudTramo > 0.0001f
                ? longitudBloques / longitudTramo
                : 1f;
            float inicioMetros = inicioMetrosOrigen * factorEscala;
            float finMetros = finMetrosOrigen * factorEscala;

            float inicioBloque = 0f;
            for (int j = 0; j < idsOrdenados.Count; j++)
            {
                BloqueVia bloque = gestorRedBloques.ObtenerBloque(idsOrdenados[j]);
                if (bloque == null)
                    return false;
                float finBloque = inicioBloque + bloque.LongitudMetros;
                if (finBloque > inicioMetros + 0.001f &&
                    inicioBloque < finMetros - 0.001f)
                    resultado.Add(bloque.Id);
                inicioBloque = finBloque;
            }
        }

        return resultado.Count > 0;
    }

    private static List<Vector3> ConstruirRutaInversa(List<TramoRecorrido> tramos)
    {
        List<Vector3> ruta = new List<Vector3>();
        for (int i = tramos.Count - 1; i >= 0; i--)
        {
            TramoRecorrido recorrido = tramos[i];
            bool haciaFin = !recorrido.HaciaFin;
            List<Vector3> puntos = ObtenerPuntosOrientados(recorrido.Tramo, haciaFin);
            float longitud = CalcularLongitud(puntos);
            float inicio = longitud - recorrido.FinMetros;
            float fin = longitud - recorrido.InicioMetros;
            List<Vector3> seccion = ObtenerSeccionPolilinea(puntos, inicio, fin);
            for (int j = 0; j < seccion.Count; j++)
                AgregarPuntoRuta(ruta, seccion[j]);
        }

        return ruta;
    }

    private void ExplorarDesvios(RutaParcial actual, Queue<RutaParcial> cola)
    {
        if (constructorVias.todosLosDesvios == null)
            return;

        foreach (DesvioVia desvio in constructorVias.todosLosDesvios)
        {
            if (desvio == null || desvio.tramoOriginal == null ||
                desvio.tramoDesvio == null || desvio.tramoDesvio.puntosCarrilIda.Count < 2)
                continue;

            if (actual.Tramo == desvio.tramoOriginal)
            {
                bool carrilCoincide = actual.Tramo.tipoVia == TipoVia.ViaSimple ||
                    desvio.EnCarrilVuelta == !actual.HaciaFin;
                if (!carrilCoincide ||
                    !IntentarObtenerDistanciaEnTramo(
                        actual.Tramo,
                        actual.HaciaFin,
                        desvio.puntoEnganche,
                        out float distanciaDesvio) ||
                    distanciaDesvio < actual.InicioTramoMetros - 0.01f ||
                    actual.Recorridos.Contains((desvio.tramoDesvio, true)))
                    continue;

                RutaParcial baseRuta = RecortarRutaParcial(actual, distanciaDesvio);
                List<Vector3> puntosRamal = ObtenerPuntosOrientados(desvio.tramoDesvio, true);
                Vector3 dirSalida = ObtenerUltimaTangente(baseRuta.CaminoIda);
                Vector3 dirEntrada = ObtenerTangenteEnDistancia(puntosRamal, 0f);
                if (Vector3.Dot(dirSalida, dirEntrada) < -0.2f)
                {
                    if (!IntentarCrearRebase(
                            baseRuta,
                            actual.Tramo,
                            actual.HaciaFin,
                            distanciaDesvio,
                            out RutaParcial rutaRebasada))
                        continue;
                    baseRuta = rutaRebasada;
                }

                EncolarTramoDesdeConexion(baseRuta, desvio.tramoDesvio, true, 0f, cola);
            }

            if (actual.Tramo != desvio.tramoDesvio ||
                !IntentarObtenerDistanciaEnTramo(
                    actual.Tramo,
                    actual.HaciaFin,
                    desvio.puntoEnganche,
                    out float distanciaRetorno) ||
                distanciaRetorno < actual.InicioTramoMetros - 0.01f)
                continue;

            RutaParcial rutaHastaDesvio = RecortarRutaParcial(actual, distanciaRetorno);
            if (desvio.tramoOriginal.tipoVia == TipoVia.ViaSimple)
            {
                if (!IntentarObtenerDistanciaEnTramo(
                        desvio.tramoOriginal,
                        true,
                        desvio.puntoEnganche,
                        out float inicioHaciaFin) ||
                    !IntentarObtenerDistanciaEnTramo(
                        desvio.tramoOriginal,
                        false,
                        desvio.puntoEnganche,
                        out float inicioHaciaInicio))
                    continue;

                EncolarRamalRetorno(
                    rutaHastaDesvio,
                    desvio.tramoOriginal,
                    true,
                    inicioHaciaFin,
                    cola);
                EncolarRamalRetorno(
                    rutaHastaDesvio,
                    desvio.tramoOriginal,
                    false,
                    inicioHaciaInicio,
                    cola);
            }
            else
            {
                bool haciaFin = !desvio.EnCarrilVuelta;
                if (!IntentarObtenerDistanciaEnTramo(
                        desvio.tramoOriginal,
                        haciaFin,
                        desvio.puntoEnganche,
                        out float inicio))
                    continue;
                EncolarTramoDesdeConexion(
                    rutaHastaDesvio,
                    desvio.tramoOriginal,
                    haciaFin,
                    inicio,
                    cola);
            }
        }
    }

    private void EncolarRamalRetorno(
        RutaParcial rutaBase,
        TramoVia tramoPrincipal,
        bool haciaFin,
        float distanciaInicio,
        Queue<RutaParcial> cola)
    {
        List<Vector3> puntosPrincipal = ObtenerPuntosOrientados(tramoPrincipal, haciaFin);
        Vector3 dirSalida = ObtenerUltimaTangente(rutaBase.CaminoIda);
        Vector3 dirEntrada = ObtenerTangenteEnDistancia(puntosPrincipal, distanciaInicio);
        if (Vector3.Dot(dirSalida, dirEntrada) < -0.2f)
        {
            bool direccionRebase = !haciaFin;
            List<Vector3> puntosRebase = ObtenerPuntosOrientados(tramoPrincipal, direccionRebase);
            if (!TramoVia.ObtenerProyeccionMasCercana(
                    puntosRebase,
                    ObtenerPuntoDesdeDistancia(puntosPrincipal, distanciaInicio),
                    0.1f,
                    out _,
                    out _,
                    out float distanciaRebase))
            {
                rebaseInsuficiente = true;
                return;
            }

            if (!IntentarCrearRebase(
                    rutaBase,
                    tramoPrincipal,
                    direccionRebase,
                    distanciaRebase,
                    out RutaParcial rutaConRebase))
                return;
            rutaBase = rutaConRebase;
        }

        EncolarTramoDesdeConexion(
            rutaBase,
            tramoPrincipal,
            haciaFin,
            distanciaInicio,
            cola,
            true);
    }

    private static Vector3 ObtenerPuntoDesdeDistancia(List<Vector3> puntos, float distancia)
    {
        float[] acumuladas = CalcularDistanciasAcumuladas(puntos);
        return PuntoEnDistancia(puntos, acumuladas, distancia);
    }

    private bool IntentarCrearRebase(
        RutaParcial rutaBase,
        TramoVia tramoPrincipal,
        bool haciaFin,
        float distanciaInicio,
        out RutaParcial rutaConRebase)
    {
        rutaConRebase = null;
        const float margenRebase = 115f;
        if (tramoPrincipal == null || tramoPrincipal.tipoVia != TipoVia.ViaSimple)
            return false;

        List<Vector3> puntosOrientados = ObtenerPuntosOrientados(tramoPrincipal, haciaFin);
        float longitudTramo = CalcularLongitud(puntosOrientados);
        if (longitudTramo - distanciaInicio < margenRebase)
        {
            rebaseInsuficiente = true;
            return false;
        }

        float distanciaFinRebase = distanciaInicio + margenRebase;
        List<Vector3> tramoSalida = ObtenerSeccionPolilinea(
            puntosOrientados,
            distanciaInicio,
            distanciaFinRebase);
        List<Vector3> tramoRetorno = new List<Vector3>(tramoSalida);
        tramoRetorno.Reverse();

        List<Vector3> camino = new List<Vector3>(rutaBase.CaminoIda);
        float longitudAntesRebase = CalcularLongitud(camino);
        for (int i = 0; i < tramoSalida.Count; i++)
            AgregarPuntoRuta(camino, tramoSalida[i]);
        float posicionInversion = CalcularLongitud(camino);
        int inicioTramoRetorno = camino.Count;
        for (int i = 0; i < tramoRetorno.Count; i++)
            AgregarPuntoRuta(camino, tramoRetorno[i]);

        List<TramoRecorrido> tramos = new List<TramoRecorrido>(rutaBase.Tramos)
        {
            new TramoRecorrido(
                tramoPrincipal,
                haciaFin,
                distanciaInicio,
                distanciaFinRebase),
            new TramoRecorrido(
                tramoPrincipal,
                !haciaFin,
                longitudTramo - distanciaFinRebase,
                longitudTramo - distanciaInicio)
        };
        HashSet<(TramoVia tramo, bool haciaFin)> recorridos =
            new HashSet<(TramoVia tramo, bool haciaFin)>(rutaBase.Recorridos)
            {
                (tramoPrincipal, haciaFin),
                (tramoPrincipal, !haciaFin)
            };
        List<float> puntosInversion = new List<float>(rutaBase.PuntosInversionMarcha)
        {
            posicionInversion
        };
        rutaConRebase = new RutaParcial
        {
            Tramo = tramoPrincipal,
            HaciaFin = !haciaFin,
            InicioTramoMetros = longitudTramo - distanciaFinRebase,
            CaminoIda = camino,
            Tramos = tramos,
            Recorridos = recorridos,
            PuntosInversionMarcha = puntosInversion,
            PuntosTramoActualCount = camino.Count - inicioTramoRetorno,
            TodoViaDoble = false,
            Saltos = rutaBase.Saltos
        };

        return CalcularLongitud(camino) > longitudAntesRebase;
    }

    private static float[] CalcularDistanciasAcumuladas(List<Vector3> puntos)
    {
        float[] acumuladas = new float[puntos.Count];
        for (int i = 1; i < puntos.Count; i++)
            acumuladas[i] = acumuladas[i - 1] + Vector3.Distance(puntos[i - 1], puntos[i]);
        return acumuladas;
    }

    private static Vector3 ObtenerUltimaTangente(List<Vector3> puntos)
    {
        if (puntos == null || puntos.Count < 2)
            return Vector3.zero;

        for (int i = puntos.Count - 1; i > 0; i--)
        {
            Vector3 direccion = puntos[i] - puntos[i - 1];
            if (direccion.sqrMagnitude > 0.000001f)
                return direccion.normalized;
        }

        return Vector3.zero;
    }

    private static Vector3 ObtenerTangenteEnDistancia(List<Vector3> puntos, float distancia)
    {
        if (puntos == null || puntos.Count < 2)
            return Vector3.zero;

        float[] acumuladas = CalcularDistanciasAcumuladas(puntos);
        for (int i = 1; i < puntos.Count; i++)
        {
            if (acumuladas[i] < distancia || acumuladas[i] - acumuladas[i - 1] <= 0.0001f)
                continue;
            return (puntos[i] - puntos[i - 1]).normalized;
        }

        return Vector3.zero;
    }

    private static void EncolarTramoDesdeConexion(
        RutaParcial rutaBase,
        TramoVia siguiente,
        bool haciaFin,
        float distanciaInicio,
        Queue<RutaParcial> cola,
        bool permitirRepeticion = false)
    {
        if (siguiente == null || siguiente.puntosCarrilIda == null)
            return;
        if (!permitirRepeticion && rutaBase.Recorridos.Contains((siguiente, haciaFin)))
            return;

        List<Vector3> puntosSiguiente = ObtenerPuntosOrientados(siguiente, haciaFin);
        float longitud = CalcularLongitud(puntosSiguiente);
        List<Vector3> seccion = ObtenerSeccionPolilinea(puntosSiguiente, distanciaInicio, longitud);
        if (seccion.Count < 2)
            return;

        List<Vector3> nuevaRuta = new List<Vector3>(rutaBase.CaminoIda);
        int inicioSeccion = nuevaRuta.Count;
        for (int i = 0; i < seccion.Count; i++)
            AgregarPuntoRuta(nuevaRuta, seccion[i]);

        List<TramoRecorrido> nuevosTramos = new List<TramoRecorrido>(rutaBase.Tramos)
        {
            new TramoRecorrido(siguiente, haciaFin, distanciaInicio, longitud)
        };
        HashSet<(TramoVia tramo, bool haciaFin)> recorridos =
            new HashSet<(TramoVia tramo, bool haciaFin)>(rutaBase.Recorridos)
            {
                (siguiente, haciaFin)
            };
        cola.Enqueue(new RutaParcial
        {
            Tramo = siguiente,
            HaciaFin = haciaFin,
            InicioTramoMetros = distanciaInicio,
            CaminoIda = nuevaRuta,
            Tramos = nuevosTramos,
            Recorridos = recorridos,
            PuntosInversionMarcha = new List<float>(rutaBase.PuntosInversionMarcha),
            PuntosTramoActualCount = nuevaRuta.Count - inicioSeccion,
            TodoViaDoble = rutaBase.TodoViaDoble && siguiente.tipoVia == TipoVia.ViaDoble,
            Saltos = rutaBase.Saltos + 1
        });
    }

    private static bool IntentarObtenerDistanciaEnTramo(
        TramoVia tramo,
        bool haciaFin,
        Vector3 punto,
        out float distancia)
    {
        List<Vector3> puntos = ObtenerPuntosOrientados(tramo, haciaFin);
        return TramoVia.ObtenerProyeccionMasCercana(
            puntos,
            punto,
            0.1f,
            out _,
            out _,
            out distancia);
    }

    private void ExplorarTramosConectados(
        RutaParcial actual,
        Queue<RutaParcial> cola)
    {
        List<TramoVia> vecinos = actual.HaciaFin
            ? actual.Tramo.tramosConectadosFin
            : actual.Tramo.tramosConectadosInicio;
        foreach (TramoVia siguiente in vecinos)
        {
            if (siguiente == null)
                continue;

            bool conectadoAlInicio = siguiente.tramosConectadosInicio.Contains(actual.Tramo);
            bool conectadoAlFin = siguiente.tramosConectadosFin.Contains(actual.Tramo);
            if (conectadoAlInicio)
            {
                if (EsCambioSentidoAbrupto(actual, siguiente, true))
                {
                    rebaseInsuficiente = true;
                    continue;
                }
                else
                    ExtenderDesdeExtremo(actual, siguiente, true, cola);
            }
            if (conectadoAlFin)
            {
                if (EsCambioSentidoAbrupto(actual, siguiente, false))
                {
                    rebaseInsuficiente = true;
                    continue;
                }
                else
                    ExtenderDesdeExtremo(actual, siguiente, false, cola);
            }
        }
    }

    private static bool EsCambioSentidoAbrupto(
        RutaParcial ruta,
        TramoVia siguiente,
        bool haciaFinSiguiente)
    {
        List<Vector3> puntosSiguientes = ObtenerPuntosOrientados(siguiente, haciaFinSiguiente);
        Vector3 direccionSalida = ObtenerUltimaTangente(ruta.CaminoIda);
        Vector3 direccionEntrada = ObtenerTangenteEnDistancia(puntosSiguientes, 0f);
        return Vector3.Dot(direccionSalida, direccionEntrada) < -0.2f;
    }

    private static void ExtenderDesdeExtremo(
        RutaParcial actual,
        TramoVia tramo,
        bool haciaFin,
        Queue<RutaParcial> cola)
    {
        if (actual.Recorridos.Contains((tramo, haciaFin)))
            return;

        List<Vector3> puntosActuales = ObtenerPuntosOrientados(actual.Tramo, actual.HaciaFin);
        float finActual = CalcularLongitud(puntosActuales);
        RutaParcial rutaBase = RecortarRutaParcial(actual, finActual);
        EncolarTramoDesdeConexion(rutaBase, tramo, haciaFin, 0f, cola);
    }

    private static void AplicarRutasCrucesConectados(List<Vector3> ruta)
    {
        if (ruta == null || ruta.Count < 2)
            return;

        foreach (CruceX cruce in ConstructorCruces.CrucesConstruidos)
        {
            if (cruce == null || !cruce.TieneAnclajes)
                continue;

            for (int origen = 1; origen <= 2; origen++)
            {
                for (int destino = 1; destino <= 2; destino++)
                    AplicarRutaCruce(ruta, cruce.ObtenerRuta(origen, destino));
            }
        }
    }

    private static void AplicarRutaCruce(List<Vector3> ruta, List<Vector3> rutaCruce)
    {
        if (rutaCruce.Count < 2)
            return;

        int inicio = IndicePuntoMasCercano(ruta, rutaCruce[0]);
        int fin = IndicePuntoMasCercano(ruta, rutaCruce[rutaCruce.Count - 1]);
        if (DistanciaHorizontal(ruta[inicio], rutaCruce[0]) > 2.5f ||
            DistanciaHorizontal(ruta[fin], rutaCruce[rutaCruce.Count - 1]) > 2.5f ||
            inicio == fin)
            return;

        if (inicio > fin)
        {
            rutaCruce.Reverse();
            int temporal = inicio;
            inicio = fin;
            fin = temporal;
        }

        ruta.RemoveRange(inicio, fin - inicio + 1);
        ruta.InsertRange(inicio, rutaCruce);
    }

    private static List<Vector3> ObtenerPuntosOrientados(TramoVia tramo, bool haciaFin)
    {
        if (tramo == null)
            return new List<Vector3>();
        if (haciaFin)
            return new List<Vector3>(tramo.puntosCarrilIda);

        List<Vector3> puntos = tramo.tipoVia == TipoVia.ViaDoble
            ? new List<Vector3>(tramo.puntosCarrilVuelta)
            : new List<Vector3>(tramo.puntosCarrilIda);
        puntos.Reverse();
        return puntos;
    }

    private static int IndicePuntoMasCercano(List<Vector3> puntos, Vector3 posicion)
    {
        int indice = 0;
        float distanciaMinima = float.MaxValue;
        for (int i = 0; i < puntos.Count; i++)
        {
            float distancia = DistanciaHorizontal(puntos[i], posicion);
            if (distancia >= distanciaMinima)
                continue;

            distanciaMinima = distancia;
            indice = i;
        }

        return indice;
    }

    private static void AgregarPuntoRuta(List<Vector3> ruta, Vector3 punto)
    {
        if (ruta.Count == 0 || (ruta[ruta.Count - 1] - punto).sqrMagnitude > 0.000001f)
            ruta.Add(punto);
    }

    private static float DistanciaHorizontal(Vector3 a, Vector3 b)
    {
        return Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
    }
}

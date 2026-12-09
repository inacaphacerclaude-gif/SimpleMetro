using System;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public class ControladorTren : MonoBehaviour
{
    [SerializeField, Min(0f)] private float aceleracionMs2 = ConfiguracionEscala.AceleracionEstandar;
    [SerializeField, Min(0.8f)] private float desaceleracionFrenadoMs2 = 0.8f;
    [SerializeField, Min(0f)] private float paradaProgramadaExtremoSegundos = 15f;

    private readonly List<Vector3> polilineaRuta = new List<Vector3>();
    private readonly List<string> rutaBloquesIds = new List<string>();
    private readonly List<float> posicionesParadaMetros = new List<float>();
    private readonly List<float> puntosInversionMarcha = new List<float>();
    private float[] distanciasAcumuladas = new float[0];
    private float longitudRutaMetros;
    private float tiempoParadaExtremo;
    private float tiempoEsperaInversion;
    private int indicePuntoInversion;
    private float velocidadActualMs;
    private float posicionCentroAnterior;
    private RelojSimulacion relojSuscrito;
    private string trenId;
    private float longitudConvoyMetros;
    private float velocidadMaximaLocomotoraMs;
    private float velocidadMaximaCargaMs;
    private bool requiereCatenaria;
    private PrioridadTren prioridad;
    private int sentidoMarcha = 1;
    private int sentidoRecorrido = 1;
    private int sentidoRecorridoAntesRetirada = 1;
    private float objetivoRetiradaMetros;
    private bool retiradaSolicitada;
    private bool retiradaActiva;
    private bool retiradaCompleta;
    private bool inicializado;
    private LineaFerroviaria lineaAsignada;
    private bool rutaInversaAsignada;

    public string Id => trenId;
    public bool Inicializado => inicializado;
    public float LongitudRutaMetros => longitudRutaMetros;
    public float PosicionCentroMetros { get; private set; }
    public float DistanciaObjetivoParadaMetros { get; private set; }
    public float DistanciaHastaProximaParadaMetros =>
        HayPuntoInversionPendiente
            ? Mathf.Max(
                0f,
                sentidoRecorrido * (puntosInversionMarcha[indicePuntoInversion] - PosicionCentroMetros))
            : float.PositiveInfinity;
    public float PosicionCentroInterpoladaMetros =>
        Mathf.Lerp(
            posicionCentroAnterior,
            PosicionCentroMetros,
            RelojSimulacion.Instancia != null
                ? RelojSimulacion.Instancia.AlphaInterpolacion
                : 1f);
    public float PosicionNarizMetros =>
        PosicionCentroMetros + SentidoMarcha * (longitudConvoyMetros * 0.5f);
    public float PosicionColaMetros =>
        PosicionCentroMetros - SentidoMarcha * (longitudConvoyMetros * 0.5f);
    public float LongitudConvoyMetros => longitudConvoyMetros;
    public float VelocidadActualMs => velocidadActualMs;
    public float VelocidadMaximaConvoyMs =>
        Mathf.Min(velocidadMaximaLocomotoraMs, velocidadMaximaCargaMs);
    public float VelocidadMaximaLocomotoraMs => velocidadMaximaLocomotoraMs;
    public float VelocidadMaximaCargaMs => velocidadMaximaCargaMs;
    public float Desaceleracion => desaceleracionFrenadoMs2;
    public float DesaceleracionFrenadoMs2 => desaceleracionFrenadoMs2;
    public bool EnParadaProgramada { get; private set; }
    public bool RequiereCatenaria => requiereCatenaria;
    public PrioridadTren Prioridad => prioridad;
    public int SentidoMarcha => sentidoMarcha;
    public int SentidoRuta => sentidoRecorrido;
    public bool RetiradaCompleta => retiradaCompleta;
    public bool RetiradaEnCurso => retiradaSolicitada || retiradaActiva;
    public bool EsperandoInicioRetirada => retiradaSolicitada;
    public List<string> RutaBloquesIds => rutaBloquesIds;
    private bool HayPuntoInversionPendiente =>
        puntosInversionMarcha.Count > 0 &&
        indicePuntoInversion >= 0 &&
        indicePuntoInversion < puntosInversionMarcha.Count;

    public void ConfigurarDesaceleracion(float desaceleracion)
    {
        if (!EsFinito(desaceleracion) || desaceleracion <= 0f)
            throw new ArgumentOutOfRangeException(nameof(desaceleracion));

        desaceleracionFrenadoMs2 = Mathf.Max(0.8f, desaceleracion);
    }

    public void SolicitarRetrocesoHasta(float posicionObjetivoMetros)
    {
        if (!inicializado || !EsFinito(posicionObjetivoMetros) ||
            posicionObjetivoMetros < longitudConvoyMetros * 0.5f ||
            posicionObjetivoMetros > longitudRutaMetros - longitudConvoyMetros * 0.5f)
            throw new ArgumentOutOfRangeException(nameof(posicionObjetivoMetros));

        if (retiradaSolicitada || retiradaActiva || retiradaCompleta)
            return;

        sentidoRecorridoAntesRetirada = sentidoRecorrido;
        objetivoRetiradaMetros = posicionObjetivoMetros;
        retiradaSolicitada = true;
        indicePuntoInversion = ObtenerIndicePuntoInversionPendiente();
        EnParadaProgramada = false;
        tiempoParadaExtremo = 0f;
    }

    public void ReanudarTrasRetirada()
    {
        if (!retiradaCompleta)
            return;

        if (sentidoRecorrido != sentidoRecorridoAntesRetirada)
        {
            sentidoRecorrido = sentidoRecorridoAntesRetirada;
            sentidoMarcha = -sentidoMarcha;
        }

        retiradaSolicitada = false;
        retiradaActiva = false;
        retiradaCompleta = false;
        indicePuntoInversion = ObtenerIndicePuntoInversionPendiente();
        ActualizarDistanciaObjetivoParada();
    }

    public void ConfigurarParadas(List<Vector3> puntosParada)
    {
        posicionesParadaMetros.Clear();
        if (puntosParada != null)
        {
            for (int i = 0; i < puntosParada.Count; i++)
            {
                float posicion = ObtenerDistanciaEnRutaMasCercana(puntosParada[i]);
                float mitadConvoy = longitudConvoyMetros * 0.5f;
                posicion = Mathf.Clamp(posicion, mitadConvoy, longitudRutaMetros - mitadConvoy);
                bool duplicada = false;
                for (int j = 0; j < posicionesParadaMetros.Count; j++)
                {
                    if (Mathf.Abs(posicionesParadaMetros[j] - posicion) <= 0.5f)
                    {
                        duplicada = true;
                        break;
                    }
                }

                if (!duplicada)
                    posicionesParadaMetros.Add(posicion);
            }
        }

        posicionesParadaMetros.Sort();
        ActualizarDistanciaObjetivoParada();
    }

    public void AsignarLinea(LineaFerroviaria linea, bool usarRutaInversa)
    {
        if (linea == null)
            throw new ArgumentNullException(nameof(linea));

        lineaAsignada = linea;
        rutaInversaAsignada = usarRutaInversa;
    }

    public void SincronizarConRutaActualizada()
    {
        if (!inicializado || lineaAsignada == null)
            return;

        Vector3 posicionMundoActual = EvaluarPuntoEnRuta(PosicionCentroMetros);
        bool rutaInversaDisponible =
            lineaAsignada.esViaDoble &&
            lineaAsignada.puntosRutaFisicaInversa != null &&
            lineaAsignada.puntosRutaFisicaInversa.Count >= 2 &&
            lineaAsignada.bloquesRutaIdsInversa != null &&
            lineaAsignada.bloquesRutaIdsInversa.Count > 0;
        bool usarRutaInversa = rutaInversaDisponible &&
            (sentidoRecorrido < 0 ||
             (lineaAsignada.tipo == TipoLinea.Circular && rutaInversaAsignada));
        List<Vector3> rutaNueva = usarRutaInversa
            ? lineaAsignada.puntosRutaFisicaInversa
            : lineaAsignada.puntosRutaFisica;
        List<string> bloquesNuevos = usarRutaInversa
            ? lineaAsignada.bloquesRutaIdsInversa
            : lineaAsignada.bloquesRutaIds;

        if (rutaNueva == null || rutaNueva.Count < 2)
        {
            Debug.LogError(
                $"No se puede sincronizar el tren '{trenId}': la línea '{lineaAsignada.nombre}' no tiene una ruta válida.",
                this);
            return;
        }

        float[] distanciasNuevas = CalcularDistanciasAcumuladas(rutaNueva);
        float longitudNueva = distanciasNuevas[distanciasNuevas.Length - 1];
        if (!EsFinito(longitudNueva) || longitudNueva <= longitudConvoyMetros)
        {
            Debug.LogError(
                $"No se puede sincronizar el tren '{trenId}': la ruta actualizada es más corta que el convoy.",
                this);
            return;
        }

        CentroControlTrafico ctc = CentroControlTrafico.Instancia;
        GestorRedBloques gestorBloques = FindFirstObjectByType<GestorRedBloques>();
        if (ctc != null)
            ctc.DarDeBajaTren(trenId);
        else if (gestorBloques != null)
            gestorBloques.LiberarTodosLosBloquesDeTren(trenId);

        if (usarRutaInversa != rutaInversaAsignada)
        {
            sentidoRecorrido = -sentidoRecorrido;
            sentidoMarcha = -sentidoMarcha;
        }
        rutaInversaAsignada = usarRutaInversa;

        polilineaRuta.Clear();
        polilineaRuta.AddRange(rutaNueva);
        rutaBloquesIds.Clear();
        if (bloquesNuevos != null)
            rutaBloquesIds.AddRange(bloquesNuevos);
        distanciasAcumuladas = distanciasNuevas;
        longitudRutaMetros = longitudNueva;
        PosicionCentroMetros = Mathf.Clamp(
            ObtenerDistanciaEnRutaMasCercana(rutaNueva, distanciasNuevas, posicionMundoActual),
            longitudConvoyMetros * 0.5f,
            longitudRutaMetros - longitudConvoyMetros * 0.5f);
        posicionCentroAnterior = PosicionCentroMetros;

        puntosInversionMarcha.Clear();
        if (usarRutaInversa)
        {
            if (lineaAsignada.puntosInversionMarcha != null)
            {
                for (int i = 0; i < lineaAsignada.puntosInversionMarcha.Count; i++)
                    puntosInversionMarcha.Add(
                        longitudNueva - lineaAsignada.puntosInversionMarcha[i]);
            }
            puntosInversionMarcha.Sort();
        }
        else if (lineaAsignada.puntosInversionMarcha != null)
        {
            puntosInversionMarcha.AddRange(lineaAsignada.puntosInversionMarcha);
            puntosInversionMarcha.Sort();
        }
        for (int i = 0; i < puntosInversionMarcha.Count; i++)
            puntosInversionMarcha[i] = Mathf.Clamp(puntosInversionMarcha[i], 0f, longitudNueva);

        indicePuntoInversion = ObtenerIndicePuntoInversionPendiente();
        tiempoEsperaInversion = 0f;
        retiradaSolicitada = false;
        retiradaActiva = false;
        retiradaCompleta = false;
        sentidoRecorridoAntesRetirada = sentidoRecorrido;
        List<Vector3> puntosParada = new List<Vector3>();
        if (lineaAsignada.paradas != null)
        {
            for (int i = 0; i < lineaAsignada.paradas.Count; i++)
            {
                Estacion estacion = lineaAsignada.paradas[i];
                if (estacion != null)
                    puntosParada.Add(estacion.PuntoVia);
            }
        }
        ConfigurarParadas(puntosParada);

        if (ctc != null)
            ctc.RegistrarTren(this);
        MarcarBloquesOcupadosActuales(gestorBloques);
    }

    public void Inicializar(
        string id,
        List<Vector3> polilineaRuta,
        List<string> bloquesIds,
        float largoConvoy,
        float velMaxLocoMs,
        float velMaxCargaMs,
        bool electrico,
        PrioridadTren prioridadServicio,
        List<float> puntosInversionMarcha = null)
    {
        ValidarInicializacion(
            id,
            polilineaRuta,
            bloquesIds,
            largoConvoy,
            velMaxLocoMs,
            velMaxCargaMs,
            prioridadServicio,
            puntosInversionMarcha);

        CentroControlTrafico ctc = CentroControlTrafico.Instancia;
        RelojSimulacion reloj = RelojSimulacion.Instancia;
        if (ctc == null)
            throw new InvalidOperationException("No hay una instancia activa de CentroControlTrafico.");
        if (reloj == null)
            throw new InvalidOperationException("No hay una instancia activa de RelojSimulacion.");

        if (inicializado)
        {
            DesuscribirDelReloj();
            if (ctc != null)
                ctc.DarDeBajaTren(trenId);
        }

        this.trenId = id;
        this.polilineaRuta.Clear();
        this.polilineaRuta.AddRange(polilineaRuta);
        rutaBloquesIds.Clear();
        rutaBloquesIds.AddRange(bloquesIds);
        distanciasAcumuladas = CalcularDistanciasAcumuladas(this.polilineaRuta);
        longitudRutaMetros = distanciasAcumuladas[distanciasAcumuladas.Length - 1];
        longitudConvoyMetros = largoConvoy;
        velocidadMaximaLocomotoraMs = velMaxLocoMs;
        velocidadMaximaCargaMs = velMaxCargaMs;
        requiereCatenaria = electrico;
        prioridad = prioridadServicio;
        this.puntosInversionMarcha.Clear();
        if (puntosInversionMarcha != null)
            this.puntosInversionMarcha.AddRange(puntosInversionMarcha);
        this.puntosInversionMarcha.Sort();
        indicePuntoInversion = 0;
        tiempoEsperaInversion = 0f;
        sentidoMarcha = 1;
        sentidoRecorrido = 1;
        sentidoRecorridoAntesRetirada = 1;
        retiradaSolicitada = false;
        retiradaActiva = false;
        retiradaCompleta = false;
        velocidadActualMs = 0f;
        tiempoParadaExtremo = 0f;
        EnParadaProgramada = false;
        PosicionCentroMetros = longitudConvoyMetros * 0.5f;
        posicionCentroAnterior = PosicionCentroMetros;
        DistanciaObjetivoParadaMetros = longitudRutaMetros - longitudConvoyMetros * 0.5f;
        posicionesParadaMetros.Clear();
        inicializado = true;

        ctc.RegistrarTren(this);
        SuscribirAlReloj(reloj);
    }

    private void OnEnable()
    {
        if (!inicializado)
            return;

        CentroControlTrafico ctc = CentroControlTrafico.Instancia;
        if (ctc != null)
            ctc.RegistrarTren(this);

        RelojSimulacion reloj = RelojSimulacion.Instancia;
        if (reloj != null)
            SuscribirAlReloj(reloj);
    }

    private void OnDisable()
    {
        DesuscribirDelReloj();
        if (inicializado && CentroControlTrafico.Instancia != null)
            CentroControlTrafico.Instancia.DarDeBajaTren(trenId);
    }

    public float CalcularDistanciaFrenadoActual()
    {
        return velocidadActualMs * velocidadActualMs /
            (2f * desaceleracionFrenadoMs2);
    }

    public Vector3 EvaluarPuntoEnRuta(float distanciaMetros)
    {
        if (polilineaRuta.Count == 0)
            return transform.position;
        if (polilineaRuta.Count == 1 || longitudRutaMetros <= 0f)
            return polilineaRuta[0];
        if (distanciaMetros <= 0f)
            return polilineaRuta[0];
        if (distanciaMetros >= longitudRutaMetros)
            return polilineaRuta[polilineaRuta.Count - 1];

        int indice = Array.BinarySearch(distanciasAcumuladas, distanciaMetros);
        if (indice >= 0)
        {
            while (indice < distanciasAcumuladas.Length - 1 &&
                   distanciasAcumuladas[indice + 1] <= distanciasAcumuladas[indice])
                indice++;
            if (indice >= distanciasAcumuladas.Length - 1)
                return polilineaRuta[polilineaRuta.Count - 1];
        }
        else
        {
            indice = ~indice - 1;
        }

        while (indice < distanciasAcumuladas.Length - 1 &&
               distanciasAcumuladas[indice + 1] <= distanciasAcumuladas[indice])
            indice++;

        float longitudSegmento = distanciasAcumuladas[indice + 1] - distanciasAcumuladas[indice];
        float t = (distanciaMetros - distanciasAcumuladas[indice]) / longitudSegmento;
        return Vector3.Lerp(polilineaRuta[indice], polilineaRuta[indice + 1], t);
    }

    private void SuscribirAlReloj(RelojSimulacion reloj)
    {
        if (relojSuscrito == reloj)
            return;

        DesuscribirDelReloj();
        relojSuscrito = reloj;
        relojSuscrito.OnTickSimulacion += SimularTick;
    }

    private void DesuscribirDelReloj()
    {
        if (relojSuscrito != null)
            relojSuscrito.OnTickSimulacion -= SimularTick;
        relojSuscrito = null;
    }

    private void SimularTick(float deltaSimulacion)
    {
        if (!inicializado || deltaSimulacion <= 0f)
            return;

        posicionCentroAnterior = PosicionCentroMetros;
        if (retiradaCompleta)
            return;

        if (retiradaSolicitada && !retiradaActiva)
        {
            velocidadActualMs = Mathf.MoveTowards(
                velocidadActualMs,
                0f,
                desaceleracionFrenadoMs2 * deltaSimulacion);
            if (velocidadActualMs <= 0.5f)
            {
                velocidadActualMs = 0f;
                sentidoRecorrido = objetivoRetiradaMetros < PosicionCentroMetros ? -1 : 1;
                if (sentidoRecorrido != sentidoRecorridoAntesRetirada)
                    sentidoMarcha = -sentidoMarcha;
                indicePuntoInversion = ObtenerIndicePuntoInversionPendiente();
                DistanciaObjetivoParadaMetros = objetivoRetiradaMetros;
                retiradaSolicitada = false;
                retiradaActiva = true;
            }
            return;
        }

        if (EnParadaProgramada)
        {
            tiempoParadaExtremo += deltaSimulacion;
            if (tiempoParadaExtremo >= paradaProgramadaExtremoSegundos)
            {
                if (EsParadaTerminal())
                {
                    bool rutaCerrada = polilineaRuta.Count > 2 &&
                        Vector2.Distance(
                            new Vector2(polilineaRuta[0].x, polilineaRuta[0].z),
                            new Vector2(
                                polilineaRuta[polilineaRuta.Count - 1].x,
                                polilineaRuta[polilineaRuta.Count - 1].z)) <= 0.5f;
                    if (rutaCerrada)
                    {
                        PosicionCentroMetros = Mathf.Repeat(
                            PosicionCentroMetros + longitudConvoyMetros,
                            longitudRutaMetros);
                        posicionCentroAnterior = PosicionCentroMetros;
                    }
                    else
                    {
                        sentidoMarcha = -sentidoMarcha;
                        sentidoRecorrido = -sentidoRecorrido;
                        indicePuntoInversion = ObtenerIndicePuntoInversionPendiente();
                    }
                }
                EnParadaProgramada = false;
                tiempoParadaExtremo = 0f;
                ActualizarDistanciaObjetivoParada();
            }

            return;
        }

        if (tiempoEsperaInversion > 0f)
        {
            tiempoEsperaInversion += deltaSimulacion;
            if (tiempoEsperaInversion >= 3f)
            {
                tiempoEsperaInversion = 0f;
                sentidoMarcha = -sentidoMarcha;
                indicePuntoInversion += sentidoRecorrido;
                ActualizarDistanciaObjetivoParada();
            }
            return;
        }

        AutorizacionMovimiento autorizacion = CentroControlTrafico.Instancia != null
            ? CentroControlTrafico.Instancia.ObtenerAutorizacion(trenId)
            : new AutorizacionMovimiento(false, 0f, 0f, null, "CTC no disponible.");
        float velocidadObjetivo = autorizacion.Valida
            ? Mathf.Min(
                velocidadMaximaLocomotoraMs,
                velocidadMaximaCargaMs,
                autorizacion.VelocidadMaximaMs)
            : 0f;
        float tasaCambio = velocidadObjetivo >= velocidadActualMs
            ? aceleracionMs2
            : desaceleracionFrenadoMs2;

        velocidadActualMs = Mathf.MoveTowards(
            velocidadActualMs,
            velocidadObjetivo,
            tasaCambio * deltaSimulacion);

        float distanciaHastaParada = Mathf.Max(
            0f,
            sentidoRecorrido * (DistanciaObjetivoParadaMetros - PosicionCentroMetros));
        float distanciaHastaInversion = DistanciaHastaProximaParadaMetros;
        float avance = velocidadActualMs * deltaSimulacion;
        if (HayPuntoInversionPendiente &&
            distanciaHastaInversion <= avance + 0.001f)
        {
            PosicionCentroMetros = puntosInversionMarcha[indicePuntoInversion];
            if (velocidadActualMs <= 0.5f)
            {
                velocidadActualMs = 0f;
                tiempoEsperaInversion = deltaSimulacion;
                posicionCentroAnterior = PosicionCentroMetros;
            }
            return;
        }

        if (avance >= distanciaHastaParada)
        {
            PosicionCentroMetros = DistanciaObjetivoParadaMetros;
            if (velocidadActualMs <= 0.5f)
            {
                velocidadActualMs = 0f;
                if (retiradaActiva)
                {
                    retiradaActiva = false;
                    retiradaCompleta = true;
                    posicionCentroAnterior = PosicionCentroMetros;
                    return;
                }
                EnParadaProgramada = true;
                tiempoParadaExtremo = 0f;
                posicionCentroAnterior = PosicionCentroMetros;
            }
            return;
        }

        PosicionCentroMetros += sentidoRecorrido * avance;
    }

    private void ActualizarDistanciaObjetivoParada()
    {
        float mitadConvoy = longitudConvoyMetros * 0.5f;
        float limiteInicio = mitadConvoy;
        float limiteFin = longitudRutaMetros - mitadConvoy;
        DistanciaObjetivoParadaMetros = sentidoRecorrido > 0 ? limiteFin : limiteInicio;

        if (sentidoRecorrido > 0)
        {
            for (int i = 0; i < posicionesParadaMetros.Count; i++)
            {
                float parada = posicionesParadaMetros[i];
                if (parada > PosicionCentroMetros + 0.5f &&
                    parada < DistanciaObjetivoParadaMetros)
                    DistanciaObjetivoParadaMetros = parada;
            }
        }
        else
        {
            for (int i = posicionesParadaMetros.Count - 1; i >= 0; i--)
            {
                float parada = posicionesParadaMetros[i];
                if (parada < PosicionCentroMetros - 0.5f &&
                    parada > DistanciaObjetivoParadaMetros)
                    DistanciaObjetivoParadaMetros = parada;
            }
        }
    }

    private bool EsParadaTerminal()
    {
        float mitadConvoy = longitudConvoyMetros * 0.5f;
        float limiteInicio = mitadConvoy;
        float limiteFin = longitudRutaMetros - mitadConvoy;
        return Mathf.Abs(DistanciaObjetivoParadaMetros - limiteInicio) <= 0.5f ||
               Mathf.Abs(DistanciaObjetivoParadaMetros - limiteFin) <= 0.5f;
    }

    private float ObtenerDistanciaEnRutaMasCercana(Vector3 punto)
    {
        float mejorDistanciaCuadrada = float.PositiveInfinity;
        float distanciaRuta = 0f;
        float mejorDistanciaRuta = 0f;
        for (int i = 1; i < polilineaRuta.Count; i++)
        {
            Vector3 inicio = polilineaRuta[i - 1];
            Vector3 delta = polilineaRuta[i] - inicio;
            Vector2 inicioPlano = new Vector2(inicio.x, inicio.z);
            Vector2 deltaPlano = new Vector2(delta.x, delta.z);
            float longitudCuadradaPlano = deltaPlano.sqrMagnitude;
            float proporcion = longitudCuadradaPlano > 0f
                ? Mathf.Clamp01(Vector2.Dot(
                    new Vector2(punto.x, punto.z) - inicioPlano,
                    deltaPlano) / longitudCuadradaPlano)
                : 0f;
            Vector3 puntoMasCercano = inicio + delta * proporcion;
            float distanciaCuadrada = (new Vector2(punto.x, punto.z) -
                new Vector2(puntoMasCercano.x, puntoMasCercano.z)).sqrMagnitude;
            if (distanciaCuadrada < mejorDistanciaCuadrada)
            {
                mejorDistanciaCuadrada = distanciaCuadrada;
                mejorDistanciaRuta = distanciaRuta + delta.magnitude * proporcion;
            }

            distanciaRuta += delta.magnitude;
        }

        return mejorDistanciaRuta;
    }

    private static float ObtenerDistanciaEnRutaMasCercana(
        List<Vector3> ruta,
        float[] distanciasAcumuladasRuta,
        Vector3 punto)
    {
        float mejorDistanciaCuadrada = float.PositiveInfinity;
        float mejorDistanciaRuta = 0f;
        Vector2 puntoPlano = new Vector2(punto.x, punto.z);

        for (int i = 1; i < ruta.Count; i++)
        {
            Vector3 inicio = ruta[i - 1];
            Vector3 delta = ruta[i] - inicio;
            Vector2 inicioPlano = new Vector2(inicio.x, inicio.z);
            Vector2 deltaPlano = new Vector2(delta.x, delta.z);
            float longitudCuadradaPlano = deltaPlano.sqrMagnitude;
            float proporcion = longitudCuadradaPlano > 0f
                ? Mathf.Clamp01(Vector2.Dot(puntoPlano - inicioPlano, deltaPlano) /
                    longitudCuadradaPlano)
                : 0f;
            Vector3 puntoMasCercano = inicio + delta * proporcion;
            Vector2 puntoMasCercanoPlano = new Vector2(puntoMasCercano.x, puntoMasCercano.z);
            float distanciaCuadrada = (puntoPlano - puntoMasCercanoPlano).sqrMagnitude;
            if (distanciaCuadrada < mejorDistanciaCuadrada)
            {
                mejorDistanciaCuadrada = distanciaCuadrada;
                mejorDistanciaRuta = distanciasAcumuladasRuta[i - 1] +
                    Vector3.Distance(inicio, ruta[i]) * proporcion;
            }
        }

        return mejorDistanciaRuta;
    }

    private int ObtenerIndicePuntoInversionPendiente()
    {
        if (sentidoRecorrido > 0)
        {
            for (int i = 0; i < puntosInversionMarcha.Count; i++)
            {
                if (puntosInversionMarcha[i] >= PosicionCentroMetros - 0.5f)
                    return i;
            }

            return puntosInversionMarcha.Count;
        }

        for (int i = puntosInversionMarcha.Count - 1; i >= 0; i--)
        {
            if (puntosInversionMarcha[i] <= PosicionCentroMetros + 0.5f)
                return i;
        }

        return -1;
    }

    private void MarcarBloquesOcupadosActuales(GestorRedBloques gestorBloques)
    {
        if (gestorBloques == null || rutaBloquesIds.Count == 0)
            return;

        float mitadConvoy = longitudConvoyMetros * 0.5f;
        float extremoInicio = PosicionCentroMetros - mitadConvoy;
        float extremoFin = PosicionCentroMetros + mitadConvoy;
        float distanciaInicioBloque = 0f;

        for (int i = 0; i < rutaBloquesIds.Count; i++)
        {
            BloqueVia bloque = gestorBloques.ObtenerBloque(rutaBloquesIds[i]);
            if (bloque == null)
                continue;

            float distanciaFinBloque = distanciaInicioBloque + bloque.LongitudMetros;
            bool ocupadoPorConvoy = distanciaFinBloque >= extremoInicio &&
                distanciaInicioBloque <= extremoFin;
            if (ocupadoPorConvoy &&
                !bloque.MarcarOcupacionFisica(trenId, sentidoRecorrido))
            {
                Debug.LogWarning(
                    $"El tren '{trenId}' no pudo recuperar la ocupación física del bloque '{bloque.Id}' al sincronizar su ruta.",
                    this);
            }

            distanciaInicioBloque = distanciaFinBloque;
        }
    }

    private static void ValidarInicializacion(
        string id,
        List<Vector3> ruta,
        List<string> bloquesIds,
        float largoConvoy,
        float velMaxLocoMs,
        float velMaxCargaMs,
        PrioridadTren prioridadServicio,
        List<float> puntosInversionMarcha)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("El ID del tren no puede estar vacio.", nameof(id));
        if (ruta == null || ruta.Count < 2)
            throw new ArgumentException("La ruta debe tener al menos dos puntos.", nameof(ruta));
        if (bloquesIds == null || bloquesIds.Count == 0)
            throw new ArgumentException("La ruta debe tener al menos un bloque.", nameof(bloquesIds));
        if (!EsFinito(largoConvoy) || largoConvoy <= 0f)
            throw new ArgumentOutOfRangeException(nameof(largoConvoy));
        if (!EsFinito(velMaxLocoMs) || velMaxLocoMs < 0f)
            throw new ArgumentOutOfRangeException(nameof(velMaxLocoMs));
        if (!EsFinito(velMaxCargaMs) || velMaxCargaMs < 0f)
            throw new ArgumentOutOfRangeException(nameof(velMaxCargaMs));
        if (!Enum.IsDefined(typeof(PrioridadTren), prioridadServicio))
            throw new ArgumentOutOfRangeException(nameof(prioridadServicio));

        for (int i = 0; i < ruta.Count; i++)
        {
            Vector3 punto = ruta[i];
            if (!EsFinito(punto.x) || !EsFinito(punto.y) || !EsFinito(punto.z))
                throw new ArgumentException("La ruta contiene coordenadas no finitas.", nameof(ruta));
        }

        float[] distancias = CalcularDistanciasAcumuladas(ruta);
        float longitudRuta = distancias[distancias.Length - 1];
        if (!EsFinito(longitudRuta) || longitudRuta <= largoConvoy)
            throw new ArgumentException("La ruta debe ser mas larga que el convoy.", nameof(ruta));

        if (puntosInversionMarcha != null)
        {
            for (int i = 0; i < puntosInversionMarcha.Count; i++)
            {
                if (!EsFinito(puntosInversionMarcha[i]) ||
                    puntosInversionMarcha[i] < 0f ||
                    puntosInversionMarcha[i] > longitudRuta)
                    throw new ArgumentOutOfRangeException(
                        nameof(puntosInversionMarcha),
                        "Los puntos de inversión deben estar dentro de la ruta.");
            }
        }
    }

    private static float[] CalcularDistanciasAcumuladas(List<Vector3> ruta)
    {
        float[] distancias = new float[ruta.Count];
        for (int i = 1; i < ruta.Count; i++)
            distancias[i] = distancias[i - 1] + Vector3.Distance(ruta[i - 1], ruta[i]);
        return distancias;
    }

    private static bool EsFinito(float valor)
    {
        return !float.IsNaN(valor) && !float.IsInfinity(valor);
    }
}

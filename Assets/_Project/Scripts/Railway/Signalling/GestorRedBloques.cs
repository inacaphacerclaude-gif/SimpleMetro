using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class GestorRedBloques : MonoBehaviour
{
    private const float ToleranciaPuntos = 0.0001f;
    public const float DistanciaMinimaTrenDivisionMetros = 35f;

    private sealed class TransferenciaEstadoTren
    {
        public ControladorTren Tren;
        public bool BloqueAntes;
        public bool OcupacionFisica;
        public bool Reserva;
        public int SentidoReserva;
    }

    [SerializeField, Min(0.01f)] private float longitudCantonMetros =
        ConfiguracionEscala.LongitudCantonMetros;

    private readonly Dictionary<string, BloqueVia> bloquesPorId =
        new Dictionary<string, BloqueVia>(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> bloquesPorTramo =
        new Dictionary<string, List<string>>(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, BloqueVia> BloquesPorId => bloquesPorId;
    public IReadOnlyDictionary<string, List<string>> BloquesPorTramo => bloquesPorTramo;

    public static event Action OnRedBloquesModificada;

    public List<BloqueVia> RegistrarTramo(
        string tramoId,
        List<Vector3> puntosCarril,
        float velocidadCategoriaMs,
        bool electrificado,
        bool bidireccional,
        bool esAnden = false,
        int sentidoPreferente = 0,
        bool esCruceX = false)
    {
        if (string.IsNullOrWhiteSpace(tramoId))
            throw new ArgumentException("El ID del tramo no puede estar vacio.", nameof(tramoId));
        if (puntosCarril == null)
            throw new ArgumentNullException(nameof(puntosCarril));
        if (float.IsNaN(velocidadCategoriaMs) ||
            float.IsInfinity(velocidadCategoriaMs) ||
            velocidadCategoriaMs < 0f)
            throw new ArgumentOutOfRangeException(nameof(velocidadCategoriaMs));
        if (sentidoPreferente < -1 || sentidoPreferente > 1)
            throw new ArgumentOutOfRangeException(nameof(sentidoPreferente));
        if (float.IsNaN(longitudCantonMetros) ||
            float.IsInfinity(longitudCantonMetros) ||
            longitudCantonMetros <= 0f)
            throw new InvalidOperationException("La longitud de canton debe ser mayor que cero.");
        if (bloquesPorTramo.ContainsKey(tramoId))
            throw new ArgumentException("El tramo ya fue registrado.", nameof(tramoId));

        List<Vector3> puntosLimpios = LimpiarPuntos(puntosCarril);
        if (puntosLimpios.Count < 2)
            throw new ArgumentException("La polilinea debe contener al menos dos puntos distintos.", nameof(puntosCarril));

        List<List<Vector3>> secciones = SubdividirPolilinea(puntosLimpios);
        List<BloqueVia> bloques = new List<BloqueVia>(secciones.Count);
        for (int i = 0; i < secciones.Count; i++)
        {
            string id = $"{tramoId}_B{i:D2}";
            if (bloquesPorId.ContainsKey(id))
                throw new ArgumentException($"El ID de bloque '{id}' ya esta registrado.", nameof(tramoId));

            bloques.Add(new BloqueVia(
                id,
                tramoId,
                secciones[i],
                velocidadCategoriaMs,
                electrificado,
                sentidoPreferente,
                esAnden,
                false,
                esCruceX));
        }

        List<string> ids = new List<string>(bloques.Count);
        for (int i = 0; i < bloques.Count; i++)
        {
            if (i > 0)
            {
                bloques[i - 1].BloquesSiguientes.Add(bloques[i]);
                bloques[i].BloquesAnteriores.Add(bloques[i - 1]);
            }

            bloquesPorId.Add(bloques[i].Id, bloques[i]);
            ids.Add(bloques[i].Id);
        }

        bloquesPorTramo.Add(tramoId, ids);
        NotificarRedBloquesModificada();
        return bloques;
    }

    public bool ConectarTramos(string tramoAId, string tramoBId)
    {
        return ConectarTramos(tramoAId, true, tramoBId, false);
    }

    public bool ConectarTramos(
        string tramoAId,
        bool extremoFinalA,
        string tramoBId,
        bool extremoFinalB)
    {
        List<string> idsA = ObtenerIdsTramo(tramoAId);
        List<string> idsB = ObtenerIdsTramo(tramoBId);
        BloqueVia bloqueA = ObtenerBloque(idsA[extremoFinalA ? idsA.Count - 1 : 0]);
        BloqueVia bloqueB = ObtenerBloque(idsB[extremoFinalB ? idsB.Count - 1 : 0]);
        List<BloqueVia> vecinosA = extremoFinalA ? bloqueA.BloquesSiguientes : bloqueA.BloquesAnteriores;
        List<BloqueVia> vecinosB = extremoFinalB ? bloqueB.BloquesSiguientes : bloqueB.BloquesAnteriores;

        bool huboCambio = AgregarUnico(vecinosA, bloqueB);
        huboCambio |= AgregarUnico(vecinosB, bloqueA);
        bloqueA.MarcarComoPuntoCruce();
        bloqueB.MarcarComoPuntoCruce();
        if (huboCambio)
            NotificarRedBloquesModificada();
        return huboCambio;
    }

    public bool EliminarTramo(string tramoId)
    {
        if (!bloquesPorTramo.TryGetValue(tramoId, out List<string> ids))
            return false;

        HashSet<BloqueVia> bloquesEliminados = new HashSet<BloqueVia>();
        for (int i = 0; i < ids.Count; i++)
            bloquesEliminados.Add(bloquesPorId[ids[i]]);

        foreach (BloqueVia bloque in bloquesPorId.Values)
        {
            bloque.BloquesSiguientes.RemoveAll(bloquesEliminados.Contains);
            bloque.BloquesAnteriores.RemoveAll(bloquesEliminados.Contains);
            foreach (BloqueVia bloqueEliminado in bloquesEliminados)
                bloque.QuitarBloqueExcluyente(bloqueEliminado);
        }

        for (int i = 0; i < ids.Count; i++)
            bloquesPorId.Remove(ids[i]);
        bloquesPorTramo.Remove(tramoId);
        NotificarRedBloquesModificada();
        return true;
    }

    public void MarcarBloquesDeTramoComoAnden(
        string tramoOrigenId,
        float inicioMetros,
        float finMetros)
    {
        if (string.IsNullOrWhiteSpace(tramoOrigenId))
            throw new ArgumentException("El ID del tramo no puede estar vacio.", nameof(tramoOrigenId));
        if (float.IsNaN(inicioMetros) || float.IsInfinity(inicioMetros) ||
            float.IsNaN(finMetros) || float.IsInfinity(finMetros))
            throw new ArgumentOutOfRangeException(nameof(inicioMetros));
        if (finMetros < inicioMetros)
        {
            float temporal = inicioMetros;
            inicioMetros = finMetros;
            finMetros = temporal;
        }
        if (!bloquesPorTramo.TryGetValue(tramoOrigenId, out List<string> idsTramo))
            return;

        float distanciaInicioBloque = 0f;
        for (int i = 0; i < idsTramo.Count; i++)
        {
            BloqueVia bloque = ObtenerBloque(idsTramo[i]);
            if (bloque == null)
                continue;

            float distanciaFinBloque = distanciaInicioBloque + bloque.LongitudMetros;
            if (distanciaFinBloque >= inicioMetros && distanciaInicioBloque <= finMetros)
                bloque.EstablecerEsAnden(true);

            distanciaInicioBloque = distanciaFinBloque;
        }
    }

    public BloqueVia ObtenerBloque(string id)
    {
        if (id == null)
            return null;

        bloquesPorId.TryGetValue(id, out BloqueVia bloque);
        return bloque;
    }

    public BloqueVia ObtenerBloqueMasCercano(string tramoId, Vector3 punto)
    {
        List<string> ids = ObtenerIdsTramo(tramoId);
        BloqueVia bloqueMasCercano = null;
        float distanciaMinimaCuadrada = float.PositiveInfinity;

        for (int i = 0; i < ids.Count; i++)
        {
            BloqueVia bloque = bloquesPorId[ids[i]];
            List<Vector3> puntos = bloque.PuntosCentro;
            for (int j = 0; j < puntos.Count - 1; j++)
            {
                Vector3 inicio = puntos[j];
                Vector3 delta = puntos[j + 1] - inicio;
                Vector2 inicioPlano = new Vector2(inicio.x, inicio.z);
                Vector2 deltaPlano = new Vector2(delta.x, delta.z);
                float longitudCuadrada = deltaPlano.sqrMagnitude;
                float proporcion = longitudCuadrada > 0f
                    ? Mathf.Clamp01(Vector2.Dot(
                        new Vector2(punto.x, punto.z) - inicioPlano,
                        deltaPlano) / longitudCuadrada)
                    : 0f;
                Vector3 puntoProyectado = inicio + delta * proporcion;
                float distanciaCuadrada = (new Vector2(punto.x, punto.z) -
                    new Vector2(puntoProyectado.x, puntoProyectado.z)).sqrMagnitude;
                if (distanciaCuadrada >= distanciaMinimaCuadrada)
                    continue;

                distanciaMinimaCuadrada = distanciaCuadrada;
                bloqueMasCercano = bloque;
            }
        }

        return bloqueMasCercano;
    }

    public bool PuedeConectarTramoEnPunto(string tramoExistenteId, Vector3 puntoConexion)
    {
        if (string.IsNullOrWhiteSpace(tramoExistenteId) ||
            !bloquesPorTramo.TryGetValue(tramoExistenteId, out List<string> idsExistentes) ||
            idsExistentes.Count == 0)
            return false;

        BloqueVia bloque = ObtenerBloqueMasCercano(tramoExistenteId, puntoConexion);
        if (bloque == null ||
            !ObtenerProyeccionEnBloque(
                bloque,
                puntoConexion,
                out Vector3 proyeccion,
                out float distancia))
            return false;

        if (bloque.Estado == EstadoBloque.Averiado)
            return false;
        if (distancia <= ToleranciaPuntos ||
            bloque.LongitudMetros - distancia <= ToleranciaPuntos)
            return true;

        return IntentarPrepararDivision(
            bloque,
            proyeccion,
            distancia,
            out _,
            out _,
            out _,
            out _);
    }

    public bool ConectarTramoEnPunto(
        string tramoExistenteId,
        Vector3 puntoConexion,
        string tramoNuevoId,
        bool extremoFinalNuevo = false)
    {
        if (!bloquesPorTramo.TryGetValue(tramoExistenteId, out List<string> idsExistentes) ||
            !bloquesPorTramo.TryGetValue(tramoNuevoId, out List<string> idsNuevos) ||
            idsExistentes.Count == 0 || idsNuevos.Count == 0)
            return false;

        BloqueVia bloqueNuevo = ObtenerBloque(
            idsNuevos[extremoFinalNuevo ? idsNuevos.Count - 1 : 0]);
        if (bloqueNuevo == null)
            return false;

        BloqueVia bloqueCercano = ObtenerBloqueMasCercano(tramoExistenteId, puntoConexion);
        if (bloqueCercano == null ||
            !ObtenerProyeccionEnBloque(bloqueCercano, puntoConexion, out Vector3 proyeccion, out float distancia))
            return false;

        List<BloqueVia> bloquesContacto;
        if (distancia <= ToleranciaPuntos)
        {
            bloquesContacto = new List<BloqueVia> { bloqueCercano };
            for (int i = 0; i < bloqueCercano.BloquesAnteriores.Count; i++)
                AgregarUnico(bloquesContacto, bloqueCercano.BloquesAnteriores[i]);
        }
        else if (bloqueCercano.LongitudMetros - distancia <= ToleranciaPuntos)
        {
            bloquesContacto = new List<BloqueVia> { bloqueCercano };
            for (int i = 0; i < bloqueCercano.BloquesSiguientes.Count; i++)
                AgregarUnico(bloquesContacto, bloqueCercano.BloquesSiguientes[i]);
        }
        else
        {
            if (!IntentarDividirBloque(bloqueCercano, proyeccion, distancia,
                    out BloqueVia bloqueAntes, out BloqueVia bloqueDespues))
                return false;
            bloquesContacto = new List<BloqueVia> { bloqueAntes, bloqueDespues };
        }

        bool huboCambio = false;
        for (int i = 0; i < bloquesContacto.Count; i++)
        {
            bloquesContacto[i].MarcarComoPuntoCruce();
            huboCambio |= ConectarBloquesBidireccional(bloquesContacto[i], bloqueNuevo);
            huboCambio |= VincularBloquesExcluyentes(bloquesContacto[i].Id, bloqueNuevo.Id);
        }
        bloqueNuevo.MarcarComoPuntoCruce();
        if (huboCambio)
            NotificarRedBloquesModificada();
        return huboCambio;
    }

    private bool IntentarDividirBloque(
        BloqueVia original,
        Vector3 puntoDivision,
        float distanciaDivision,
        out BloqueVia bloqueAntes,
        out BloqueVia bloqueDespues)
    {
        bloqueAntes = null;
        bloqueDespues = null;
        if (!IntentarPrepararDivision(
                original,
                puntoDivision,
                distanciaDivision,
                out List<Vector3> puntosAntes,
                out List<Vector3> puntosDespues,
                out List<TransferenciaEstadoTren> transferencias,
                out string motivo))
        {
            Debug.LogError($"No se puede dividir el bloque '{original.Id}': {motivo}", this);
            return false;
        }

        string idAntes = original.Id + "_A";
        string idDespues = original.Id + "_B";
        List<string> idsTramo = bloquesPorTramo[original.TramoOrigenId];
        int indiceOriginal = idsTramo.IndexOf(original.Id);

        bloqueAntes = new BloqueVia(
            idAntes,
            original.TramoOrigenId,
            puntosAntes,
            original.VelocidadLimiteMs,
            original.Electrificado,
            original.SentidoPreferente,
            original.EsAnden,
            original.EsPuntoCruce,
            original.EsCruceX);
        bloqueDespues = new BloqueVia(
            idDespues,
            original.TramoOrigenId,
            puntosDespues,
            original.VelocidadLimiteMs,
            original.Electrificado,
            original.SentidoPreferente,
            original.EsAnden,
            original.EsPuntoCruce,
            original.EsCruceX);
        AgregarUnico(bloqueAntes.BloquesSiguientes, bloqueDespues);
        AgregarUnico(bloqueDespues.BloquesAnteriores, bloqueAntes);

        if (!AplicarTransferenciasEstadoTren(
                transferencias,
                bloqueAntes,
                bloqueDespues,
                out motivo))
        {
            Debug.LogError($"No se puede dividir el bloque '{original.Id}': {motivo}", this);
            bloqueAntes = null;
            bloqueDespues = null;
            return false;
        }

        List<BloqueVia> existentes = new List<BloqueVia>(bloquesPorId.Values);
        for (int i = 0; i < existentes.Count; i++)
        {
            BloqueVia otro = existentes[i];
            if (otro == original)
                continue;

            Vector3 inicioOriginal = original.PuntosCentro[0];
            Vector3 finOriginal = original.PuntosCentro[original.PuntosCentro.Count - 1];
            Vector3 inicioOtro = otro.PuntosCentro[0];
            Vector3 finOtro = otro.PuntosCentro[otro.PuntosCentro.Count - 1];
            float distanciaAlInicio = Mathf.Min(
                Vector3.Distance(inicioOtro, inicioOriginal),
                Vector3.Distance(finOtro, inicioOriginal));
            float distanciaAlFinal = Mathf.Min(
                Vector3.Distance(inicioOtro, finOriginal),
                Vector3.Distance(finOtro, finOriginal));
            BloqueVia bloqueConexion = distanciaAlInicio <= distanciaAlFinal
                ? bloqueAntes
                : bloqueDespues;

            if (otro.BloquesSiguientes.Remove(original))
            {
                AgregarUnico(otro.BloquesSiguientes, bloqueConexion);
                AgregarUnico(bloqueConexion.BloquesAnteriores, otro);
            }
            if (otro.BloquesAnteriores.Remove(original))
            {
                AgregarUnico(otro.BloquesAnteriores, bloqueConexion);
                AgregarUnico(bloqueConexion.BloquesSiguientes, otro);
            }
            if (otro.BloquesExcluyentes.Contains(original))
            {
                otro.QuitarBloqueExcluyente(original);
                otro.AgregarBloqueExcluyente(bloqueAntes);
                otro.AgregarBloqueExcluyente(bloqueDespues);
                bloqueAntes.AgregarBloqueExcluyente(otro);
                bloqueDespues.AgregarBloqueExcluyente(otro);
            }
        }

        idsTramo.RemoveAt(indiceOriginal);
        idsTramo.Insert(indiceOriginal, idDespues);
        idsTramo.Insert(indiceOriginal, idAntes);
        bloquesPorId.Remove(original.Id);
        bloquesPorId.Add(idAntes, bloqueAntes);
        bloquesPorId.Add(idDespues, bloqueDespues);
        NotificarRedBloquesModificada();
        return true;
    }

    private bool IntentarPrepararDivision(
        BloqueVia original,
        Vector3 puntoDivision,
        float distanciaDivision,
        out List<Vector3> puntosAntes,
        out List<Vector3> puntosDespues,
        out List<TransferenciaEstadoTren> transferencias,
        out string motivo)
    {
        puntosAntes = null;
        puntosDespues = null;
        transferencias = new List<TransferenciaEstadoTren>();
        motivo = "el bloque no está disponible para dividirse.";

        if (original == null || original.Estado == EstadoBloque.Averiado)
            return false;
        if (original.Estado != EstadoBloque.Libre &&
            original.Estado != EstadoBloque.Reservado &&
            original.Estado != EstadoBloque.Ocupado)
            return false;
        if (original.Estado == EstadoBloque.Ocupado &&
            original.TrenesEnBloque.Count == 0 &&
            string.IsNullOrWhiteSpace(original.TrenPropietarioId))
        {
            motivo = "el bloque aparece ocupado, pero no tiene un tren propietario.";
            return false;
        }

        string idAntes = original.Id + "_A";
        string idDespues = original.Id + "_B";
        if (bloquesPorId.ContainsKey(idAntes) || bloquesPorId.ContainsKey(idDespues))
        {
            motivo = $"ya existen los IDs generados al dividir '{original.Id}'.";
            return false;
        }

        if (!bloquesPorTramo.TryGetValue(original.TramoOrigenId, out List<string> idsTramo) ||
            !idsTramo.Contains(original.Id))
        {
            motivo = $"el bloque '{original.Id}' no está en la secuencia de su tramo.";
            return false;
        }

        if (!IntentarDividirPolilinea(
                original.PuntosCentro,
                distanciaDivision,
                puntoDivision,
                out puntosAntes,
                out puntosDespues))
        {
            motivo = "la geometría del bloque no se puede dividir en ese punto.";
            return false;
        }

        Dictionary<string, ControladorTren> trenesActivos =
            new Dictionary<string, ControladorTren>(StringComparer.Ordinal);
        CentroControlTrafico centroControl = CentroControlTrafico.Instancia;
        if (centroControl != null)
        {
            foreach (ControladorTren tren in centroControl.TrenesRegistrados)
                AgregarTrenActivo(tren, trenesActivos);
        }
        else
        {
            ControladorTren[] controladores =
                FindObjectsByType<ControladorTren>(FindObjectsSortMode.None);
            for (int i = 0; i < controladores.Length; i++)
                AgregarTrenActivo(controladores[i], trenesActivos);
        }

        Dictionary<string, TransferenciaEstadoTren> porTren =
            new Dictionary<string, TransferenciaEstadoTren>(StringComparer.Ordinal);
        foreach (string trenId in original.TrenesEnBloque)
        {
            if (!IntentarAgregarTransferencia(
                    trenId,
                    true,
                    false,
                    0,
                    puntoDivision,
                    puntosAntes,
                    puntosDespues,
                    trenesActivos,
                    porTren,
                    out motivo))
                return false;
        }

        if (original.Estado == EstadoBloque.Ocupado &&
            !string.IsNullOrWhiteSpace(original.TrenPropietarioId) &&
            !original.TrenesEnBloque.Contains(original.TrenPropietarioId) &&
            !IntentarAgregarTransferencia(
                original.TrenPropietarioId,
                true,
                false,
                0,
                puntoDivision,
                puntosAntes,
                puntosDespues,
                trenesActivos,
                porTren,
                out motivo))
            return false;

        if (original.Estado == EstadoBloque.Reservado)
        {
            int sentidoReserva = original.SentidoActivo;
            if (!IntentarAgregarTransferencia(
                    original.TrenPropietarioId,
                    false,
                    true,
                    sentidoReserva,
                    puntoDivision,
                    puntosAntes,
                    puntosDespues,
                    trenesActivos,
                    porTren,
                    out motivo))
                return false;
        }

        string propietarioAntes = null;
        string propietarioDespues = null;
        foreach (KeyValuePair<string, TransferenciaEstadoTren> entrada in porTren)
        {
            TransferenciaEstadoTren transferencia = entrada.Value;
            if (!transferencia.OcupacionFisica && !transferencia.Reserva)
                continue;

            string propietario = transferencia.BloqueAntes
                ? propietarioAntes
                : propietarioDespues;
            if (propietario != null && propietario != entrada.Key)
            {
                motivo = "hay más de un tren que no se puede asignar al mismo sub-bloque.";
                return false;
            }
            if (transferencia.BloqueAntes)
                propietarioAntes = entrada.Key;
            else
                propietarioDespues = entrada.Key;
        }

        transferencias = new List<TransferenciaEstadoTren>(porTren.Values);
        motivo = null;
        return true;
    }

    private static void AgregarTrenActivo(
        ControladorTren tren,
        Dictionary<string, ControladorTren> trenesActivos)
    {
        if (tren == null || !tren.isActiveAndEnabled || !tren.Inicializado ||
            string.IsNullOrWhiteSpace(tren.Id) || trenesActivos.ContainsKey(tren.Id))
            return;

        trenesActivos.Add(tren.Id, tren);
    }

    private bool IntentarAgregarTransferencia(
        string trenId,
        bool ocupacionFisica,
        bool reserva,
        int sentidoReserva,
        Vector3 puntoDivision,
        List<Vector3> puntosAntes,
        List<Vector3> puntosDespues,
        Dictionary<string, ControladorTren> trenesActivos,
        Dictionary<string, TransferenciaEstadoTren> transferencias,
        out string motivo)
    {
        motivo = null;
        if (string.IsNullOrWhiteSpace(trenId) ||
            !trenesActivos.TryGetValue(trenId, out ControladorTren tren))
        {
            motivo = "no se pudo localizar el tren que ocupa o reserva el bloque.";
            return false;
        }

        Vector3 posicionTren = tren.EvaluarPuntoEnRuta(tren.PosicionCentroMetros);
        Vector2 deltaCorte = new Vector2(
            posicionTren.x - puntoDivision.x,
            posicionTren.z - puntoDivision.z);
        if (deltaCorte.sqrMagnitude <
            DistanciaMinimaTrenDivisionMetros * DistanciaMinimaTrenDivisionMetros)
        {
            motivo = "hay un tren demasiado cerca del punto de división.";
            return false;
        }

        float distanciaAntes = DistanciaHorizontalCuadradaAPolilinea(posicionTren, puntosAntes);
        float distanciaDespues = DistanciaHorizontalCuadradaAPolilinea(posicionTren, puntosDespues);
        bool bloqueAntes = distanciaAntes <= distanciaDespues;
        if (!transferencias.TryGetValue(trenId, out TransferenciaEstadoTren transferencia))
        {
            transferencia = new TransferenciaEstadoTren
            {
                Tren = tren,
                BloqueAntes = bloqueAntes
            };
            transferencias.Add(trenId, transferencia);
        }
        else if (transferencia.BloqueAntes != bloqueAntes)
        {
            motivo = "la ocupación y la reserva del tren apuntan a sub-bloques distintos.";
            return false;
        }

        transferencia.OcupacionFisica |= ocupacionFisica;
        transferencia.Reserva |= reserva;
        if (reserva)
        {
            transferencia.SentidoReserva =
                sentidoReserva == 1 || sentidoReserva == -1
                    ? sentidoReserva
                    : tren.SentidoRuta;
        }
        return true;
    }

    private static bool AplicarTransferenciasEstadoTren(
        List<TransferenciaEstadoTren> transferencias,
        BloqueVia bloqueAntes,
        BloqueVia bloqueDespues,
        out string motivo)
    {
        for (int i = 0; i < transferencias.Count; i++)
        {
            TransferenciaEstadoTren transferencia = transferencias[i];
            BloqueVia destino = transferencia.BloqueAntes ? bloqueAntes : bloqueDespues;
            if (transferencia.OcupacionFisica &&
                !destino.MarcarOcupacionFisica(
                    transferencia.Tren.Id,
                    transferencia.Tren.SentidoRuta))
            {
                motivo = $"no se pudo transferir la ocupación del tren '{transferencia.Tren.Id}'.";
                return false;
            }

            if (transferencia.Reserva &&
                !destino.Reservar(transferencia.Tren.Id, transferencia.SentidoReserva))
            {
                motivo = $"no se pudo transferir la reserva del tren '{transferencia.Tren.Id}'.";
                return false;
            }
        }

        motivo = null;
        return true;
    }

    private static float DistanciaHorizontalCuadradaAPolilinea(
        Vector3 punto,
        List<Vector3> polilinea)
    {
        float distanciaMinima = float.PositiveInfinity;
        Vector2 puntoPlano = new Vector2(punto.x, punto.z);
        for (int i = 0; i < polilinea.Count - 1; i++)
        {
            Vector3 inicio = polilinea[i];
            Vector3 delta = polilinea[i + 1] - inicio;
            Vector2 inicioPlano = new Vector2(inicio.x, inicio.z);
            Vector2 deltaPlano = new Vector2(delta.x, delta.z);
            float longitudCuadrada = deltaPlano.sqrMagnitude;
            float proporcion = longitudCuadrada > 0f
                ? Mathf.Clamp01(Vector2.Dot(puntoPlano - inicioPlano, deltaPlano) / longitudCuadrada)
                : 0f;
            Vector2 proyeccion = inicioPlano + deltaPlano * proporcion;
            distanciaMinima = Mathf.Min(distanciaMinima, (puntoPlano - proyeccion).sqrMagnitude);
        }

        return distanciaMinima;
    }

    private static bool IntentarDividirPolilinea(
        List<Vector3> puntos,
        float distanciaDivision,
        Vector3 puntoDivision,
        out List<Vector3> puntosAntes,
        out List<Vector3> puntosDespues)
    {
        puntosAntes = new List<Vector3>();
        puntosDespues = new List<Vector3>();
        if (puntos == null || puntos.Count < 2)
            return false;

        float distanciaAcumulada = 0f;
        bool insertado = false;
        for (int i = 0; i < puntos.Count - 1; i++)
        {
            Vector3 inicio = puntos[i];
            Vector3 fin = puntos[i + 1];
            float longitud = Vector3.Distance(inicio, fin);
            float finSegmento = distanciaAcumulada + longitud;
            if (!insertado && distanciaDivision <= finSegmento + ToleranciaPuntos)
            {
                puntosAntes.Add(inicio);
                if (Vector3.Distance(puntosAntes[puntosAntes.Count - 1], puntoDivision) > ToleranciaPuntos)
                    puntosAntes.Add(puntoDivision);

                if (Vector3.Distance(puntoDivision, fin) > ToleranciaPuntos)
                    puntosDespues.Add(puntoDivision);
                puntosDespues.Add(fin);
                insertado = true;
            }
            else if (!insertado)
            {
                puntosAntes.Add(inicio);
            }
            else
            {
                puntosDespues.Add(fin);
            }

            distanciaAcumulada = finSegmento;
        }

        if (!insertado || puntosAntes.Count < 2 || puntosDespues.Count < 2)
            return false;

        return true;
    }

    private static bool ObtenerProyeccionEnBloque(
        BloqueVia bloque,
        Vector3 punto,
        out Vector3 proyeccion,
        out float distancia)
    {
        return TramoVia.ObtenerProyeccionMasCercana(
            bloque.PuntosCentro,
            punto,
            float.MaxValue,
            out proyeccion,
            out _,
            out distancia);
    }

    private static bool ConectarBloquesBidireccional(BloqueVia primero, BloqueVia segundo)
    {
        bool huboCambio = AgregarUnico(primero.BloquesSiguientes, segundo);
        huboCambio |= AgregarUnico(primero.BloquesAnteriores, segundo);
        huboCambio |= AgregarUnico(segundo.BloquesSiguientes, primero);
        huboCambio |= AgregarUnico(segundo.BloquesAnteriores, primero);
        return huboCambio;
    }

    public bool VincularBloquesExcluyentes(string bloqueAId, string bloqueBId)
    {
        BloqueVia bloqueA = ObtenerBloque(bloqueAId);
        BloqueVia bloqueB = ObtenerBloque(bloqueBId);
        if (bloqueA == null || bloqueB == null || bloqueA == bloqueB)
            return false;

        bool huboCambio = !bloqueA.BloquesExcluyentes.Any(bloque => bloque == bloqueB);
        bloqueA.AgregarBloqueExcluyente(bloqueB);
        bloqueB.AgregarBloqueExcluyente(bloqueA);
        return huboCambio;
    }

    public void VincularBloquesExcluyentesEnGrupo(IReadOnlyList<string> idsBloques)
    {
        if (idsBloques == null)
            throw new ArgumentNullException(nameof(idsBloques));

        for (int i = 0; i < idsBloques.Count; i++)
        {
            for (int j = i + 1; j < idsBloques.Count; j++)
                VincularBloquesExcluyentes(idsBloques[i], idsBloques[j]);
        }
    }

    public void LiberarTodosLosBloquesDeTren(string trenId)
    {
        if (string.IsNullOrWhiteSpace(trenId))
            return;

        foreach (BloqueVia bloque in bloquesPorId.Values)
        {
            bloque.LiberarOcupacionFisica(trenId);
            bloque.LiberarReserva(trenId);
        }
    }

    private static void NotificarRedBloquesModificada()
    {
        OnRedBloquesModificada?.Invoke();
    }

    private List<string> ObtenerIdsTramo(string tramoId)
    {
        if (string.IsNullOrWhiteSpace(tramoId))
            throw new ArgumentException("El ID del tramo no puede estar vacio.", nameof(tramoId));
        if (!bloquesPorTramo.TryGetValue(tramoId, out List<string> ids))
            throw new KeyNotFoundException($"No existe el tramo '{tramoId}'.");

        return ids;
    }

    private List<Vector3> LimpiarPuntos(List<Vector3> puntos)
    {
        List<Vector3> resultado = new List<Vector3>(puntos.Count);
        for (int i = 0; i < puntos.Count; i++)
        {
            Vector3 punto = puntos[i];
            if (!EsFinito(punto.x) || !EsFinito(punto.y) || !EsFinito(punto.z))
                throw new ArgumentException("La polilinea contiene coordenadas no finitas.", nameof(puntos));
            if (resultado.Count == 0 ||
                Vector3.Distance(resultado[resultado.Count - 1], punto) > ToleranciaPuntos)
                resultado.Add(punto);
        }

        return resultado;
    }

    private List<List<Vector3>> SubdividirPolilinea(List<Vector3> puntos)
    {
        List<List<Vector3>> secciones = new List<List<Vector3>>();
        List<Vector3> seccionActual = new List<Vector3> { puntos[0] };
        float longitudActual = 0f;

        for (int i = 1; i < puntos.Count; i++)
        {
            Vector3 inicio = puntos[i - 1];
            Vector3 delta = puntos[i] - inicio;
            float longitudSegmento = delta.magnitude;
            Vector3 direccion = delta / longitudSegmento;
            float recorrido = 0f;

            while (recorrido < longitudSegmento)
            {
                float espacioDisponible = longitudCantonMetros - longitudActual;
                float avance = Mathf.Min(espacioDisponible, longitudSegmento - recorrido);
                recorrido += avance;
                Vector3 punto = inicio + direccion * recorrido;

                if (Vector3.Distance(seccionActual[seccionActual.Count - 1], punto) > ToleranciaPuntos)
                    seccionActual.Add(punto);
                longitudActual += avance;

                if (longitudActual >= longitudCantonMetros - ToleranciaPuntos)
                {
                    if (seccionActual.Count > 1)
                        secciones.Add(seccionActual);

                    seccionActual = new List<Vector3> { punto };
                    longitudActual = 0f;
                }
            }
        }

        if (seccionActual.Count > 1)
            secciones.Add(seccionActual);

        return secciones;
    }

    private static bool AgregarUnico(List<BloqueVia> bloques, BloqueVia bloque)
    {
        if (bloques.Contains(bloque))
            return false;

        bloques.Add(bloque);
        return true;
    }

    private static bool EsFinito(float valor)
    {
        return !float.IsNaN(valor) && !float.IsInfinity(valor);
    }
}

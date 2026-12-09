using System;
using System.Collections.Generic;
using UnityEngine;

public enum PrioridadTren
{
    Mercancias = 0,
    Regional = 1,
    AltaVelocidad = 2
}

public enum TipoPropuestaCTC
{
    EsperarEnSenal,
    CederPasoEnApartadero,
    DesviarPorRutaAlternativa,
    ReprogramarSalida
}

public struct AutorizacionMovimiento
{
    public bool Valida { get; }
    public float VelocidadMaximaMs { get; }
    public float DistanciaLibreMetros { get; }
    public string BloqueLimitanteId { get; }
    public string MotivoLimite { get; }

    public AutorizacionMovimiento(
        bool valida,
        float velocidadMaximaMs,
        float distanciaLibreMetros,
        string bloqueLimitanteId,
        string motivoLimite)
    {
        Valida = valida;
        VelocidadMaximaMs = velocidadMaximaMs;
        DistanciaLibreMetros = distanciaLibreMetros;
        BloqueLimitanteId = bloqueLimitanteId;
        MotivoLimite = motivoLimite;
    }
}

public sealed class PropuestaCTC
{
    public string TrenId { get; }
    public TipoPropuestaCTC Tipo { get; }
    public string BloqueLimitanteId { get; }
    public string Motivo { get; }
    public int Ciclo { get; }

    public PropuestaCTC(
        string trenId,
        TipoPropuestaCTC tipo,
        string bloqueLimitanteId,
        string motivo,
        int ciclo)
    {
        TrenId = trenId;
        Tipo = tipo;
        BloqueLimitanteId = bloqueLimitanteId;
        Motivo = motivo;
        Ciclo = ciclo;
    }
}

public class CentroControlTrafico : MonoBehaviour
{
    [SerializeField] private GestorRedBloques gestorRedBloques;
    [SerializeField, Min(0f)] private float margenSeguridadMetros =
        ConfiguracionEscala.MargenSeguridadTrenes;

    private readonly Dictionary<string, ControladorTren> trenes =
        new Dictionary<string, ControladorTren>(StringComparer.Ordinal);
    private readonly Dictionary<string, AutorizacionMovimiento> autorizaciones =
        new Dictionary<string, AutorizacionMovimiento>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> conflictosActivos =
        new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> propuestasActivas =
        new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> trenesEsperandoA =
        new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> bloqueLimitantePorTren =
        new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly Dictionary<string, ReservaCorredor> reservasCorredorPorTren =
        new Dictionary<string, ReservaCorredor>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> propietarioCorredorPorBloque =
        new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly Dictionary<string, RetiradaPendiente> bloqueALiberarPorRetirada =
        new Dictionary<string, RetiradaPendiente>(StringComparer.Ordinal);
    private readonly HashSet<string> erroresInformados = new HashSet<string>(StringComparer.Ordinal);

    private RelojSimulacion relojSuscrito;
    private int cicloActual;
    private bool avisoGestorEmitido;
    private bool avisoRelojEmitido;

    public static CentroControlTrafico Instancia { get; private set; }
    public IReadOnlyCollection<ControladorTren> TrenesRegistrados => trenes.Values;

    public event Action<ControladorTren, AutorizacionMovimiento> OnAutorizacionEmitida;
    public event Action<ControladorTren, string, string> OnConflictoDetectado;
    public event Action<ControladorTren, PropuestaCTC> OnPropuestaCreada;

    private struct SegmentoRuta
    {
        public BloqueVia Bloque;
        public float Inicio;
        public float Fin;

        public SegmentoRuta(BloqueVia bloque, float inicio)
        {
            Bloque = bloque;
            Inicio = inicio;
            Fin = inicio + bloque.LongitudMetros;
        }
    }

    private sealed class ReservaCorredor
    {
        public string TrenId;
        public int Sentido;
        public float InicioMetros;
        public float FinMetros;
        public readonly HashSet<string> Bloques = new HashSet<string>(StringComparer.Ordinal);
    }

    private sealed class RetiradaPendiente
    {
        public string BloqueId;
        public string TrenPrioritarioId;
        public float TiempoEsperandoSegundos;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ReiniciarInstancia()
    {
        Instancia = null;
    }

    private void Awake()
    {
        if (Instancia != null && Instancia != this)
        {
            Destroy(this);
            return;
        }

        Instancia = this;
    }

    private void OnEnable()
    {
        if (Instancia == null)
            Instancia = this;

        if (Instancia == this)
            IntentarSuscribirAlReloj();
    }

    private void Start()
    {
        ResolverGestorRedBloques();
        IntentarSuscribirAlReloj();
        if (relojSuscrito == null && !avisoRelojEmitido)
        {
            Debug.LogError("CentroControlTrafico necesita una instancia activa de RelojSimulacion.", this);
            avisoRelojEmitido = true;
        }
        RegistrarControladoresActivos();
    }

    private void Update()
    {
        if (relojSuscrito == null)
            IntentarSuscribirAlReloj();
        if (gestorRedBloques == null)
            ResolverGestorRedBloques();
    }

    private void OnDisable()
    {
        DesuscribirDelReloj();
        if (gestorRedBloques != null)
        {
            foreach (BloqueVia bloque in gestorRedBloques.BloquesPorId.Values)
            {
                foreach (string trenId in trenes.Keys)
                    bloque.LiberarReserva(trenId);
            }
        }
        autorizaciones.Clear();
        LiberarTodasLasReservasDeCorredor();
        trenesEsperandoA.Clear();
        bloqueLimitantePorTren.Clear();
        bloqueALiberarPorRetirada.Clear();
        if (Instancia == this)
            Instancia = null;
    }

    private void OnDestroy()
    {
        DesuscribirDelReloj();
        if (Instancia == this)
            Instancia = null;
    }

    public void RegistrarTren(ControladorTren tren)
    {
        if (tren == null)
            throw new ArgumentNullException(nameof(tren));
        if (!tren.Inicializado)
            throw new InvalidOperationException("El tren debe inicializarse antes de registrarse en el CTC.");
        if (string.IsNullOrWhiteSpace(tren.Id))
            throw new ArgumentException("El tren debe tener un ID estable.", nameof(tren));

        if (trenes.TryGetValue(tren.Id, out ControladorTren registrado))
        {
            if (registrado == tren)
                return;

            throw new InvalidOperationException($"Ya existe otro tren registrado con el ID '{tren.Id}'.");
        }

        trenes.Add(tren.Id, tren);
    }

    public void DarDeBajaTren(string trenId)
    {
        if (string.IsNullOrWhiteSpace(trenId))
            return;

        if (gestorRedBloques != null)
            gestorRedBloques.LiberarTodosLosBloquesDeTren(trenId);

        trenes.Remove(trenId);
        autorizaciones.Remove(trenId);
        conflictosActivos.Remove(trenId);
        propuestasActivas.Remove(trenId);
        trenesEsperandoA.Remove(trenId);
        bloqueLimitantePorTren.Remove(trenId);
        bloqueALiberarPorRetirada.Remove(trenId);
        LiberarReservaCorredor(trenId);
    }

    public AutorizacionMovimiento ObtenerAutorizacion(string trenId)
    {
        if (!string.IsNullOrWhiteSpace(trenId) &&
            autorizaciones.TryGetValue(trenId, out AutorizacionMovimiento autorizacion))
            return autorizacion;

        return new AutorizacionMovimiento(
            false,
            0f,
            0f,
            null,
            "El tren no tiene una autorizacion vigente.");
    }

    private void IntentarSuscribirAlReloj()
    {
        RelojSimulacion reloj = RelojSimulacion.Instancia;
        if (reloj == null)
            return;
        if (reloj == relojSuscrito)
            return;

        DesuscribirDelReloj();
        relojSuscrito = reloj;
        relojSuscrito.OnTickSimulacion += ProcesarTick;
        avisoRelojEmitido = false;
    }

    private void DesuscribirDelReloj()
    {
        if (relojSuscrito != null)
            relojSuscrito.OnTickSimulacion -= ProcesarTick;
        relojSuscrito = null;
    }

    private void ResolverGestorRedBloques()
    {
        if (gestorRedBloques == null)
            gestorRedBloques = FindFirstObjectByType<GestorRedBloques>();

        if (gestorRedBloques == null && !avisoGestorEmitido)
        {
            Debug.LogError("CentroControlTrafico necesita una instancia activa de GestorRedBloques.", this);
            avisoGestorEmitido = true;
        }
        else if (gestorRedBloques != null)
        {
            avisoGestorEmitido = false;
        }
    }

    private void RegistrarControladoresActivos()
    {
        ControladorTren[] controladores = FindObjectsByType<ControladorTren>(FindObjectsSortMode.None);
        for (int i = 0; i < controladores.Length; i++)
        {
            if (controladores[i].Inicializado)
                RegistrarTren(controladores[i]);
        }
    }

    private void ProcesarTick(float deltaSimulacion)
    {
        if (gestorRedBloques == null)
            ResolverGestorRedBloques();
        if (gestorRedBloques == null)
        {
            RevocarAutorizaciones("No hay un GestorRedBloques activo.");
            return;
        }

        cicloActual++;
        List<ControladorTren> trenesActivos = ObtenerTrenesActivos();
        ActualizarOcupacionFisica(trenesActivos);
        ActualizarReservasCorredor();
        ReanudarRetiradasDespejadas(deltaSimulacion);
        trenesEsperandoA.Clear();
        bloqueLimitantePorTren.Clear();

        for (int i = 0; i < trenesActivos.Count; i++)
            LiberarReservasPrevias(trenesActivos[i]);

        for (int i = 0; i < trenesActivos.Count; i++)
        {
            ControladorTren tren = trenesActivos[i];
            AutorizacionMovimiento autorizacion = EvaluarTren(tren);
            autorizaciones[tren.Id] = autorizacion;
            OnAutorizacionEmitida?.Invoke(tren, autorizacion);
        }

        ResolverInterbloqueos();
    }

    private List<ControladorTren> ObtenerTrenesActivos()
    {
        List<string> idsCaducados = new List<string>();
        List<ControladorTren> activos = new List<ControladorTren>(trenes.Count);
        foreach (KeyValuePair<string, ControladorTren> par in trenes)
        {
            if (par.Value == null)
                idsCaducados.Add(par.Key);
            else
                activos.Add(par.Value);
        }

        for (int i = 0; i < idsCaducados.Count; i++)
            DarDeBajaTren(idsCaducados[i]);

        activos.Sort((a, b) =>
        {
            int porPrioridad = b.Prioridad.CompareTo(a.Prioridad);
            return porPrioridad != 0 ? porPrioridad : string.CompareOrdinal(a.Id, b.Id);
        });
        return activos;
    }

    private void ActualizarOcupacionFisica(List<ControladorTren> trenesActivos)
    {
        foreach (BloqueVia bloque in gestorRedBloques.BloquesPorId.Values)
        {
            for (int i = 0; i < trenesActivos.Count; i++)
                bloque.LiberarOcupacionFisica(trenesActivos[i].Id);
        }

        for (int i = 0; i < trenesActivos.Count; i++)
        {
            ControladorTren tren = trenesActivos[i];
            List<string> ruta = tren.RutaBloquesIds;
            if (ruta == null || ruta.Count == 0 ||
                !EsFinito(tren.PosicionColaMetros) || !EsFinito(tren.PosicionNarizMetros) ||
                (tren.SentidoRuta != 1 && tren.SentidoRuta != -1))
                continue;

            float inicioTren = Mathf.Min(tren.PosicionColaMetros, tren.PosicionNarizMetros);
            float finTren = Mathf.Max(tren.PosicionColaMetros, tren.PosicionNarizMetros);
            float inicioBloque = 0f;
            for (int indice = 0; indice < ruta.Count; indice++)
            {
                BloqueVia bloque = gestorRedBloques.ObtenerBloque(ruta[indice]);
                if (bloque == null)
                {
                    InformarErrorUnaVez(
                        $"ruta-fisica-{tren.Id}-{ruta[indice]}",
                        $"El tren '{tren.Id}' referencia el bloque inexistente '{ruta[indice]}'.");
                    break;
                }

                float finBloque = inicioBloque + bloque.LongitudMetros;
                if (finTren >= inicioBloque && inicioTren <= finBloque &&
                    !bloque.MarcarOcupacionFisica(tren.Id, tren.SentidoRuta))
                {
                    InformarErrorUnaVez(
                        $"sentido-fisico-{tren.Id}",
                        $"El sentido de marcha del tren '{tren.Id}' no es valido para registrar su ocupacion.");
                }

                inicioBloque = finBloque;
            }
        }
    }

    private void LiberarReservasPrevias(ControladorTren tren)
    {
        foreach (BloqueVia bloque in gestorRedBloques.BloquesPorId.Values)
        {
            if (!propietarioCorredorPorBloque.TryGetValue(bloque.Id, out string propietario) ||
                !string.Equals(propietario, tren.Id, StringComparison.Ordinal))
                bloque.LiberarReserva(tren.Id);
        }
    }

    private bool IntentarReservarCorredor(
        ControladorTren tren,
        List<SegmentoRuta> ruta,
        int indiceNariz,
        float posicionNariz,
        float distanciaMaxima,
        out BloqueVia bloqueLimitante,
        out string motivo,
        out string trenBloqueador)
    {
        bloqueLimitante = null;
        motivo = null;
        trenBloqueador = null;
        if (reservasCorredorPorTren.ContainsKey(tren.Id))
            return true;

        int sentido = tren.SentidoRuta;
        int indiceInicio = -1;
        float distanciaHastaCorredor = 0f;
        for (int indice = indiceNariz;
             indice >= 0 && indice < ruta.Count;
             indice += sentido)
        {
            SegmentoRuta segmento = ruta[indice];
            BloqueVia bloque = segmento.Bloque;
            if (EsPuntoSeguroCorredor(bloque))
            {
                distanciaHastaCorredor += indice == indiceNariz
                    ? (sentido > 0
                        ? segmento.Fin - posicionNariz
                        : posicionNariz - segmento.Inicio)
                    : bloque.LongitudMetros;
                if (distanciaHastaCorredor > distanciaMaxima)
                    return true;
                continue;
            }

            indiceInicio = indice;
            if (indice == indiceNariz)
                distanciaHastaCorredor += sentido > 0
                    ? Mathf.Max(0f, segmento.Inicio - posicionNariz)
                    : Mathf.Max(0f, posicionNariz - segmento.Fin);
            break;
        }

        if (indiceInicio < 0 || distanciaHastaCorredor > distanciaMaxima)
            return true;

        List<BloqueVia> bloquesCorredor = new List<BloqueVia>();
        float finCorredor = sentido > 0 ? ruta[indiceInicio].Inicio : ruta[indiceInicio].Fin;
        for (int indice = indiceInicio;
             indice >= 0 && indice < ruta.Count;
             indice += sentido)
        {
            SegmentoRuta segmento = ruta[indice];
            BloqueVia bloque = segmento.Bloque;
            if (bloque.EsAnden || bloque.SentidoPreferente != 0)
            {
                bloquesCorredor.Add(bloque);
                finCorredor = sentido > 0 ? segmento.Fin : segmento.Inicio;
                break;
            }

            if (EsPuntoSeguroCorredor(bloque))
            {
                bloquesCorredor.Add(bloque);
                finCorredor = sentido > 0 ? segmento.Fin : segmento.Inicio;
                break;
            }

            bloquesCorredor.Add(bloque);
            finCorredor = sentido > 0 ? segmento.Fin : segmento.Inicio;
            if (EsPuntoSeguroCorredor(bloque))
                break;
        }

        if (bloquesCorredor.Count == 0)
            return true;

        for (int i = 0; i < bloquesCorredor.Count; i++)
        {
            BloqueVia bloque = bloquesCorredor[i];
            if (propietarioCorredorPorBloque.TryGetValue(bloque.Id, out string propietario) &&
                !string.Equals(propietario, tren.Id, StringComparison.Ordinal))
            {
                ControladorTren trenPropietario = ObtenerTren(propietario);
                bool ocupado = reservasCorredorPorTren.TryGetValue(
                    propietario,
                    out ReservaCorredor reservaExistente) &&
                    EstaOcupandoCorredor(reservaExistente, propietario);
                if (trenPropietario != null &&
                    tren.Prioridad > trenPropietario.Prioridad &&
                    !ocupado)
                {
                    LiberarReservaCorredor(propietario);
                }
                else
                {
                    bloqueLimitante = bloque;
                    trenBloqueador = propietario;
                    motivo = $"El corredor de vía única está reservado por el tren '{propietario}'.";
                    return false;
                }
            }

            string motivoBloque = ObtenerMotivoBloque(tren, bloque);
            if (motivoBloque != null || !bloque.PuedeReservar(tren.Id, sentido))
            {
                bloqueLimitante = bloque;
                trenBloqueador = ObtenerTrenBloqueador(bloque, tren.Id);
                motivo = motivoBloque ?? "El corredor no está libre para reservarse por completo.";
                return false;
            }
        }

        ReservaCorredor reserva = new ReservaCorredor
        {
            TrenId = tren.Id,
            Sentido = sentido,
            InicioMetros = sentido > 0
                ? ruta[indiceInicio].Inicio
                : ruta[indiceInicio].Fin,
            FinMetros = finCorredor
        };
        for (int i = 0; i < bloquesCorredor.Count; i++)
        {
            BloqueVia bloque = bloquesCorredor[i];
            if (!bloque.Reservar(tren.Id, sentido))
            {
                LiberarReservaCorredor(reserva);
                bloqueLimitante = bloque;
                trenBloqueador = ObtenerTrenBloqueador(bloque, tren.Id);
                motivo = "No se pudo reservar íntegramente el corredor.";
                return false;
            }

            reserva.Bloques.Add(bloque.Id);
        }

        reservasCorredorPorTren[tren.Id] = reserva;
        foreach (string idBloque in reserva.Bloques)
            propietarioCorredorPorBloque[idBloque] = tren.Id;
        return true;
    }

    private static bool EsPuntoSeguroCorredor(BloqueVia bloque)
    {
        if (bloque.EsAnden || bloque.EsCruceX || bloque.SentidoPreferente != 0)
            return true;
        if (!bloque.EsPuntoCruce)
            return false;

        foreach (BloqueVia vecino in bloque.BloquesSiguientes)
        {
            if (vecino.EsAnden)
                return true;
        }
        foreach (BloqueVia vecino in bloque.BloquesAnteriores)
        {
            if (vecino.EsAnden)
                return true;
        }
        return false;
    }

    private void ActualizarReservasCorredor()
    {
        List<string> liberar = new List<string>();
        foreach (KeyValuePair<string, ReservaCorredor> par in reservasCorredorPorTren)
        {
            ControladorTren tren = ObtenerTren(par.Key);
            ReservaCorredor reserva = par.Value;
            if (tren == null)
            {
                liberar.Add(par.Key);
                continue;
            }

            float colaRuta = tren.PosicionCentroMetros -
                reserva.Sentido * tren.LongitudConvoyMetros * 0.5f;
            if (reserva.Sentido * (colaRuta - reserva.FinMetros) >= -0.01f)
                liberar.Add(par.Key);
        }

        for (int i = 0; i < liberar.Count; i++)
            LiberarReservaCorredor(liberar[i]);
    }

    private void LiberarReservaCorredor(string trenId)
    {
        if (!reservasCorredorPorTren.TryGetValue(trenId, out ReservaCorredor reserva))
            return;

        foreach (string idBloque in reserva.Bloques)
        {
            BloqueVia bloque = gestorRedBloques != null
                ? gestorRedBloques.ObtenerBloque(idBloque)
                : null;
            if (bloque != null)
                bloque.LiberarReserva(trenId);
            if (propietarioCorredorPorBloque.TryGetValue(idBloque, out string propietario) &&
                string.Equals(propietario, trenId, StringComparison.Ordinal))
                propietarioCorredorPorBloque.Remove(idBloque);
        }
        reservasCorredorPorTren.Remove(trenId);
    }

    private void LiberarReservaCorredor(ReservaCorredor reserva)
    {
        foreach (string idBloque in reserva.Bloques)
        {
            BloqueVia bloque = gestorRedBloques != null
                ? gestorRedBloques.ObtenerBloque(idBloque)
                : null;
            if (bloque != null)
                bloque.LiberarReserva(reserva.TrenId);
        }
    }

    private void LiberarTodasLasReservasDeCorredor()
    {
        List<string> trenesConReserva = new List<string>(reservasCorredorPorTren.Keys);
        for (int i = 0; i < trenesConReserva.Count; i++)
            LiberarReservaCorredor(trenesConReserva[i]);
        propietarioCorredorPorBloque.Clear();
    }

    private bool TieneMayorPrioridad(
        ControladorTren a,
        ControladorTren b,
        string bloqueConflictoId = null)
    {
        if (a == null)
            return false;
        if (b == null)
            return true;

        BloqueVia bloqueConflicto = !string.IsNullOrEmpty(bloqueConflictoId) &&
            gestorRedBloques != null
                ? gestorRedBloques.ObtenerBloque(bloqueConflictoId)
                : null;
        if (bloqueConflicto != null)
        {
            bool aEnConflicto = TrenOcupaBloqueOExcluyente(a.Id, bloqueConflicto);
            bool bEnConflicto = TrenOcupaBloqueOExcluyente(b.Id, bloqueConflicto);
            if (aEnConflicto != bEnConflicto)
                return aEnConflicto;
        }

        int porCategoria = a.Prioridad.CompareTo(b.Prioridad);
        if (porCategoria != 0)
            return porCategoria > 0;

        if (EsFinito(a.VelocidadActualMs) && EsFinito(b.VelocidadActualMs) &&
            Mathf.Abs(a.VelocidadActualMs - b.VelocidadActualMs) > 0.5f)
            return a.VelocidadActualMs > b.VelocidadActualMs;

        if (bloqueConflicto != null)
        {
            float distanciaA = DistanciaHorizontalAlConflicto(a, bloqueConflicto);
            float distanciaB = DistanciaHorizontalAlConflicto(b, bloqueConflicto);
            if (EsFinito(distanciaA) && !EsFinito(distanciaB))
                return true;
            if (!EsFinito(distanciaA) && EsFinito(distanciaB))
                return false;
            if (EsFinito(distanciaA) && EsFinito(distanciaB) &&
                Mathf.Abs(distanciaA - distanciaB) > 0.1f)
                return distanciaA < distanciaB;
        }

        return string.CompareOrdinal(a.Id, b.Id) < 0;
    }

    private static bool TrenOcupaBloqueOExcluyente(string trenId, BloqueVia bloque)
    {
        if (bloque == null)
            return false;
        if (bloque.TrenesEnBloque.Contains(trenId))
            return true;

        foreach (BloqueVia excluyente in bloque.BloquesExcluyentes)
        {
            if (excluyente.TrenesEnBloque.Contains(trenId))
                return true;
        }
        return false;
    }

    private static float DistanciaHorizontalAlConflicto(
        ControladorTren tren,
        BloqueVia bloque)
    {
        Vector3 posicion = tren.EvaluarPuntoEnRuta(tren.PosicionCentroMetros);
        if (!EsFinito(posicion.x) || !EsFinito(posicion.z))
            return float.PositiveInfinity;

        float distanciaMinimaCuadrada =
            DistanciaHorizontalCuadradaAPolilinea(posicion, bloque.PuntosCentro);
        foreach (BloqueVia excluyente in bloque.BloquesExcluyentes)
        {
            distanciaMinimaCuadrada = Mathf.Min(
                distanciaMinimaCuadrada,
                DistanciaHorizontalCuadradaAPolilinea(posicion, excluyente.PuntosCentro));
        }

        return Mathf.Sqrt(distanciaMinimaCuadrada);
    }

    private static float DistanciaHorizontalCuadradaAPolilinea(
        Vector3 punto,
        List<Vector3> polilinea)
    {
        if (polilinea == null || polilinea.Count == 0)
            return float.PositiveInfinity;

        Vector2 puntoPlano = new Vector2(punto.x, punto.z);
        if (polilinea.Count == 1)
            return (puntoPlano - new Vector2(polilinea[0].x, polilinea[0].z)).sqrMagnitude;

        float distanciaMinima = float.PositiveInfinity;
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
            distanciaMinima = Mathf.Min(
                distanciaMinima,
                (puntoPlano - proyeccion).sqrMagnitude);
        }

        return distanciaMinima;
    }

    private void ResolverInterbloqueos()
    {
        HashSet<string> paresProcesados = new HashSet<string>(StringComparer.Ordinal);
        List<KeyValuePair<string, string>> esperas =
            new List<KeyValuePair<string, string>>(trenesEsperandoA);

        for (int i = 0; i < esperas.Count; i++)
        {
            string trenAId = esperas[i].Key;
            string trenBId = esperas[i].Value;
            if (string.IsNullOrEmpty(trenAId) || string.IsNullOrEmpty(trenBId) ||
                string.Equals(trenAId, trenBId, StringComparison.Ordinal))
                continue;

            string clavePar = string.CompareOrdinal(trenAId, trenBId) < 0
                ? $"{trenAId}|{trenBId}"
                : $"{trenBId}|{trenAId}";
            if (!paresProcesados.Add(clavePar))
                continue;

            ControladorTren trenA = ObtenerTren(trenAId);
            ControladorTren trenB = ObtenerTren(trenBId);
            if (trenA == null || trenB == null)
                continue;

            bool mutuo = trenesEsperandoA.TryGetValue(trenBId, out string esperaB) &&
                         string.Equals(esperaB, trenAId, StringComparison.Ordinal);
            bool bloqueadoSinSalida =
                autorizaciones.TryGetValue(trenBId, out AutorizacionMovimiento autB) &&
                !autB.Valida;
            if (!mutuo && !bloqueadoSinSalida)
                continue;

            string bloqueConflictoId =
                bloqueLimitantePorTren.TryGetValue(trenAId, out string bloqueA)
                    ? bloqueA
                    : bloqueLimitantePorTren.TryGetValue(trenBId, out string bloqueB)
                        ? bloqueB
                        : null;
            ControladorTren trenPrioritario =
                TieneMayorPrioridad(trenA, trenB, bloqueConflictoId) ? trenA : trenB;
            ControladorTren trenSecundario =
                trenPrioritario == trenA ? trenB : trenA;

            string bloqueALiberar = bloqueLimitantePorTren.TryGetValue(
                trenPrioritario.Id,
                out string bloqueId)
                ? bloqueId
                : bloqueConflictoId;

            LiberarReservaCorredor(trenSecundario.Id);
            LiberarReservasAdelantadas(trenSecundario.Id);

            BloqueVia bloqueObjetivo = !string.IsNullOrEmpty(bloqueALiberar)
                ? gestorRedBloques.ObtenerBloque(bloqueALiberar)
                : null;
            bool secundarioOcupaConflicto = bloqueObjetivo != null &&
                TrenOcupaBloqueOExcluyente(trenSecundario.Id, bloqueObjetivo);

            if (secundarioOcupaConflicto &&
                !trenSecundario.RetiradaEnCurso &&
                !trenSecundario.RetiradaCompleta &&
                IntentarObtenerPuntoSeguroDetras(
                    trenSecundario,
                    out float puntoRetirada,
                    out float distanciaRetirada))
            {
                trenSecundario.SolicitarRetrocesoHasta(puntoRetirada);
                bloqueALiberarPorRetirada[trenSecundario.Id] = new RetiradaPendiente
                {
                    BloqueId = bloqueALiberar,
                    TrenPrioritarioId = trenPrioritario.Id,
                    TiempoEsperandoSegundos = 0f
                };
                CrearPropuestaSimple(
                    trenSecundario,
                    TipoPropuestaCTC.CederPasoEnApartadero,
                    bloqueALiberar,
                    $"Prioridad otorgada a '{trenPrioritario.Id}': retirada ({distanciaRetirada:F1} m).");
            }

            if (!trenPrioritario.RetiradaEnCurso && !trenPrioritario.RetiradaCompleta)
            {
                AutorizacionMovimiento nuevaAutorizacion = EvaluarTren(trenPrioritario);
                autorizaciones[trenPrioritario.Id] = nuevaAutorizacion;
                OnAutorizacionEmitida?.Invoke(trenPrioritario, nuevaAutorizacion);
            }
        }
    }

    private bool IntentarObtenerPuntoSeguroDetras(
        ControladorTren tren,
        out float puntoObjetivo,
        out float distancia)
    {
        puntoObjetivo = 0f;
        distancia = float.PositiveInfinity;
        if (!IntentarConstruirRuta(
                tren,
                out List<SegmentoRuta> ruta,
                out float longitudRuta,
                out _))
            return false;

        float narizRuta = tren.PosicionCentroMetros +
            tren.SentidoRuta * tren.LongitudConvoyMetros * 0.5f;
        int indice = ObtenerIndiceNariz(ruta, narizRuta, tren.SentidoRuta);
        if (indice < 0)
            return false;

        for (int i = indice; i >= 0 && i < ruta.Count; i -= tren.SentidoRuta)
        {
            BloqueVia bloque = ruta[i].Bloque;
            if (!EsPuntoSeguroRetirada(bloque))
                continue;

            float centroBloque = tren.SentidoRuta > 0
                ? ruta[i].Fin - tren.LongitudConvoyMetros * 0.5f - margenSeguridadMetros
                : ruta[i].Inicio + tren.LongitudConvoyMetros * 0.5f + margenSeguridadMetros;
            centroBloque = Mathf.Clamp(
                centroBloque,
                tren.LongitudConvoyMetros * 0.5f,
                longitudRuta - tren.LongitudConvoyMetros * 0.5f);
            float avanceRelativo = tren.SentidoRuta *
                (centroBloque - tren.PosicionCentroMetros);
            if (avanceRelativo >= -0.5f)
                continue;

            float distanciaCandidata = -avanceRelativo;
            if (distanciaCandidata >= distancia)
                continue;

            puntoObjetivo = centroBloque;
            distancia = distanciaCandidata;
        }

        return !float.IsPositiveInfinity(distancia);
    }

    private static bool EsPuntoSeguroRetirada(BloqueVia bloque)
    {
        if (bloque.EsAnden || bloque.SentidoPreferente != 0)
            return true;
        if (!bloque.EsPuntoCruce)
            return false;

        foreach (BloqueVia vecino in bloque.BloquesSiguientes)
        {
            if (vecino.EsAnden)
                return true;
        }
        foreach (BloqueVia vecino in bloque.BloquesAnteriores)
        {
            if (vecino.EsAnden)
                return true;
        }
        return false;
    }

    private void LiberarReservasAdelantadas(string trenId)
    {
        if (gestorRedBloques == null)
            return;

        foreach (BloqueVia bloque in gestorRedBloques.BloquesPorId.Values)
        {
            if (!bloque.TrenesEnBloque.Contains(trenId))
                bloque.LiberarReserva(trenId);
        }
    }

    private bool TrenOcupaOReservaBloqueOExcluyente(string trenId, BloqueVia bloque)
    {
        if (bloque == null)
            return false;
        if (bloque.TrenesEnBloque.Contains(trenId) ||
            string.Equals(bloque.TrenPropietarioId, trenId, StringComparison.Ordinal))
            return true;

        foreach (BloqueVia excluyente in bloque.BloquesExcluyentes)
        {
            if (excluyente.TrenesEnBloque.Contains(trenId) ||
                string.Equals(excluyente.TrenPropietarioId, trenId, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private void ReanudarRetiradasDespejadas(float deltaSimulacion)
    {
        List<string> reanudar = new List<string>();
        foreach (KeyValuePair<string, RetiradaPendiente> par in bloqueALiberarPorRetirada)
        {
            ControladorTren tren = ObtenerTren(par.Key);
            RetiradaPendiente info = par.Value;
            if (tren == null)
            {
                reanudar.Add(par.Key);
                continue;
            }

            if (!tren.RetiradaCompleta)
                continue;

            info.TiempoEsperandoSegundos += deltaSimulacion;
            BloqueVia bloque = !string.IsNullOrEmpty(info.BloqueId) && gestorRedBloques != null
                ? gestorRedBloques.ObtenerBloque(info.BloqueId)
                : null;
            ControladorTren prioritario = ObtenerTren(info.TrenPrioritarioId);

            bool secundarioSalio = bloque == null ||
                !TrenOcupaOReservaBloqueOExcluyente(tren.Id, bloque);
            bool prioritarioDespejoConflicto = prioritario == null || bloque == null ||
                (!TrenOcupaOReservaBloqueOExcluyente(prioritario.Id, bloque) &&
                 info.TiempoEsperandoSegundos >= 2f);

            if (secundarioSalio && prioritarioDespejoConflicto)
                reanudar.Add(par.Key);
        }

        for (int i = 0; i < reanudar.Count; i++)
        {
            string trenId = reanudar[i];
            ControladorTren tren = ObtenerTren(trenId);
            if (tren != null)
                tren.ReanudarTrasRetirada();
            bloqueALiberarPorRetirada.Remove(trenId);
        }
    }

    private void LiberarReservasTren(string trenId)
    {
        foreach (BloqueVia bloque in gestorRedBloques.BloquesPorId.Values)
            bloque.LiberarReserva(trenId);
    }

    private ControladorTren ObtenerTren(string trenId)
    {
        return trenes.TryGetValue(trenId, out ControladorTren tren) ? tren : null;
    }

    private bool EstaOcupandoCorredor(ReservaCorredor reserva, string trenId)
    {
        foreach (string idBloque in reserva.Bloques)
        {
            BloqueVia bloque = gestorRedBloques.ObtenerBloque(idBloque);
            if (bloque != null && bloque.TrenesEnBloque.Contains(trenId))
                return true;
        }

        return false;
    }

    private static string ObtenerTrenBloqueador(BloqueVia bloque, string trenId)
    {
        if (bloque == null)
            return null;

        if (!string.IsNullOrEmpty(bloque.TrenPropietarioId) &&
            !string.Equals(bloque.TrenPropietarioId, trenId, StringComparison.Ordinal))
            return bloque.TrenPropietarioId;

        foreach (string ocupante in bloque.TrenesEnBloque)
        {
            if (!string.Equals(ocupante, trenId, StringComparison.Ordinal))
                return ocupante;
        }

        foreach (BloqueVia excluyente in bloque.BloquesExcluyentes)
        {
            if (!string.IsNullOrEmpty(excluyente.TrenPropietarioId) &&
                !string.Equals(excluyente.TrenPropietarioId, trenId, StringComparison.Ordinal))
                return excluyente.TrenPropietarioId;

            foreach (string ocupanteExcluyente in excluyente.TrenesEnBloque)
            {
                if (!string.Equals(ocupanteExcluyente, trenId, StringComparison.Ordinal))
                    return ocupanteExcluyente;
            }
        }
        return null;
    }

    private AutorizacionMovimiento EvaluarTren(ControladorTren tren)
    {
        if (tren.RetiradaCompleta || tren.EsperandoInicioRetirada)
            return new AutorizacionMovimiento(false, 0f, 0f, null, "Retirada de interbloqueo en curso.");

        if (!DatosTrenValidos(tren, out string errorDatos))
            return DenegarPorDatosInvalidos(tren, errorDatos);

        if (!IntentarConstruirRuta(tren, out List<SegmentoRuta> ruta, out float longitudRuta, out string errorRuta))
            return DenegarPorRutaInvalida(tren, errorRuta);

        if (tren.PosicionNarizMetros < 0f || tren.PosicionNarizMetros > longitudRuta)
            return DenegarPorRutaInvalida(tren, "La posicion de la nariz esta fuera de la ruta registrada.");

        float posicionNarizRuta = tren.PosicionCentroMetros +
            tren.SentidoRuta * tren.LongitudConvoyMetros * 0.5f;
        int indiceNariz = ObtenerIndiceNariz(ruta, posicionNarizRuta, tren.SentidoRuta);
        if (indiceNariz < 0)
            return DenegarPorRutaInvalida(tren, "No se pudo localizar la nariz del tren en su ruta.");

        float distanciaFrenado = tren.CalcularDistanciaFrenadoActual() + 30f;
        float distanciaObjetivo = distanciaFrenado + margenSeguridadMetros;
        if (!IntentarReservarCorredor(
                tren,
                ruta,
                indiceNariz,
                posicionNarizRuta,
                distanciaObjetivo,
                out BloqueVia bloqueCorredorLimitante,
                out string motivoCorredor,
                out string trenBloqueador))
        {
            if (!string.IsNullOrEmpty(trenBloqueador))
                trenesEsperandoA[tren.Id] = trenBloqueador;
            if (bloqueCorredorLimitante != null)
            {
                bloqueLimitantePorTren[tren.Id] = bloqueCorredorLimitante.Id;
                NotificarConflicto(tren, bloqueCorredorLimitante.Id, motivoCorredor);
                CrearPropuesta(tren, bloqueCorredorLimitante, null, motivoCorredor);
            }
            return new AutorizacionMovimiento(
                false,
                0f,
                0f,
                bloqueCorredorLimitante != null ? bloqueCorredorLimitante.Id : null,
                motivoCorredor);
        }

        float distanciaRecorridaLibre = 0f;
        float velocidadLimite = Mathf.Min(
            tren.VelocidadMaximaLocomotoraMs,
            tren.VelocidadMaximaCargaMs);
        BloqueVia bloqueLimitante = null;
        BloqueVia ultimoApartaderoLibre = null;
        string motivoLimite = "Distancia de seguridad cubierta.";
        bool hayLimitante = false;
        int indice = indiceNariz;

        while (true)
        {
            SegmentoRuta segmento = ruta[indice];
            BloqueVia bloque = segmento.Bloque;
            string motivoBloque = ObtenerMotivoBloque(tren, bloque);
            if (motivoBloque == null && !bloque.TrenesEnBloque.Contains(tren.Id) &&
                !bloque.Reservar(tren.Id, tren.SentidoRuta))
                motivoBloque = "El bloque no se pudo reservar en el sentido de marcha solicitado.";

            if (motivoBloque != null)
            {
                bloqueLimitante = bloque;
                motivoLimite = motivoBloque;
                hayLimitante = true;
                bloqueLimitantePorTren[tren.Id] = bloque.Id;
                string trenBloqueadorInterno = ObtenerTrenBloqueador(bloque, tren.Id);
                if (!string.IsNullOrEmpty(trenBloqueadorInterno))
                    trenesEsperandoA[tren.Id] = trenBloqueadorInterno;
                NotificarConflicto(tren, bloque.Id, motivoLimite);
                break;
            }

            velocidadLimite = Mathf.Min(velocidadLimite, bloque.VelocidadLimiteMs);
            if (bloque.EsAnden)
                ultimoApartaderoLibre = bloque;

            float longitudHastaSalida = indice == indiceNariz
                ? (tren.SentidoRuta > 0
                    ? segmento.Fin - posicionNarizRuta
                    : posicionNarizRuta - segmento.Inicio)
                : bloque.LongitudMetros;
            distanciaRecorridaLibre += Mathf.Max(0f, longitudHastaSalida);

            if (distanciaRecorridaLibre >= distanciaObjetivo)
                break;

            int siguienteIndice = indice + tren.SentidoRuta;
            if (siguienteIndice < 0 || siguienteIndice >= ruta.Count)
            {
                bloqueLimitante = bloque;
                motivoLimite = "Fin de la ruta sin un bloque siguiente registrado.";
                hayLimitante = true;
                NotificarConflicto(tren, bloque.Id, motivoLimite);
                break;
            }

            indice = siguienteIndice;
        }

        if (!hayLimitante)
        {
            conflictosActivos.Remove(tren.Id);
            propuestasActivas.Remove(tren.Id);
        }
        else
        {
            CrearPropuesta(tren, bloqueLimitante, ultimoApartaderoLibre, motivoLimite);
        }

        float distanciaLibre = distanciaRecorridaLibre;
        float distanciaLibreParaFrenado = Mathf.Max(0f, distanciaLibre - margenSeguridadMetros);
        float velocidadPorBloque = Mathf.Sqrt(
            2f * tren.Desaceleracion * distanciaLibreParaFrenado);
        float distanciaHastaFinVia = tren.SentidoRuta > 0
            ? tren.LongitudRutaMetros - posicionNarizRuta
            : posicionNarizRuta;
        float distanciaHastaObjetivo = tren.SentidoRuta *
            (tren.DistanciaObjetivoParadaMetros +
             tren.SentidoRuta * tren.LongitudConvoyMetros * 0.5f -
             posicionNarizRuta);
        float distanciaHastaParada = Mathf.Max(
            0f,
            Mathf.Min(distanciaHastaFinVia, distanciaHastaObjetivo));
        distanciaHastaParada = Mathf.Min(
            distanciaHastaParada,
            tren.DistanciaHastaProximaParadaMetros);
        float desaceleracionServicio = tren.DesaceleracionFrenadoMs2 * 0.65f;
        float velocidadPorParada = Mathf.Sqrt(
            2f * desaceleracionServicio * Mathf.Max(0f, distanciaHastaParada));
        velocidadLimite = Mathf.Min(
            velocidadLimite,
            velocidadPorBloque,
            velocidadPorParada);

        return new AutorizacionMovimiento(
            true,
            Mathf.Max(0f, velocidadLimite),
            distanciaLibre,
            bloqueLimitante != null ? bloqueLimitante.Id : null,
            motivoLimite);
    }

    private string ObtenerMotivoBloque(ControladorTren tren, BloqueVia bloque)
    {
        if (bloque.Estado == EstadoBloque.Averiado)
            return "El bloque esta averiado.";

        foreach (string trenEnBloque in bloque.TrenesEnBloque)
        {
            if (!string.Equals(trenEnBloque, tren.Id, StringComparison.Ordinal))
                return $"El bloque esta ocupado por el tren '{trenEnBloque}'.";
        }

        if (bloque.Estado == EstadoBloque.Ocupado && !bloque.TrenesEnBloque.Contains(tren.Id))
            return "El bloque esta ocupado por otro tren.";
        if (bloque.Estado == EstadoBloque.Reservado &&
            !string.Equals(bloque.TrenPropietarioId, tren.Id, StringComparison.Ordinal))
            return $"El bloque esta reservado por el tren '{bloque.TrenPropietarioId}'.";
        if (tren.RequiereCatenaria && !bloque.Electrificado)
            return "El tren requiere catenaria y el bloque no esta electrificado.";
        return null;
    }

    private bool DatosTrenValidos(ControladorTren tren, out string motivo)
    {
        if (!Enum.IsDefined(typeof(PrioridadTren), tren.Prioridad))
        {
            motivo = "La prioridad del tren no es valida.";
            return false;
        }
        if ((tren.SentidoMarcha != 1 && tren.SentidoMarcha != -1) ||
            (tren.SentidoRuta != 1 && tren.SentidoRuta != -1))
        {
            motivo = "El sentido de marcha o de recorrido debe ser +1 o -1.";
            return false;
        }
        if (!EsFinito(tren.PosicionColaMetros) || !EsFinito(tren.PosicionNarizMetros))
        {
            motivo = "Las posiciones del tren deben ser finitas.";
            return false;
        }
        if (!EsFinito(tren.VelocidadMaximaLocomotoraMs) || tren.VelocidadMaximaLocomotoraMs < 0f ||
            !EsFinito(tren.VelocidadMaximaCargaMs) || tren.VelocidadMaximaCargaMs < 0f ||
            !EsFinito(tren.DesaceleracionFrenadoMs2) ||
            tren.DesaceleracionFrenadoMs2 <= 0f ||
            !EsFinito(tren.DistanciaObjetivoParadaMetros) ||
            !EsFinito(tren.VelocidadActualMs) || tren.VelocidadActualMs < 0f)
        {
            motivo = "Las velocidades y la desaceleracion del tren deben ser finitas y no negativas.";
            return false;
        }
        if (!EsFinito(margenSeguridadMetros) || margenSeguridadMetros < 0f)
        {
            motivo = "El margen de seguridad debe ser finito y no negativo.";
            return false;
        }

        float distanciaFrenado = tren.CalcularDistanciaFrenadoActual();
        if (!EsFinito(distanciaFrenado))
        {
            motivo = "No se pudo calcular una distancia de frenado finita.";
            return false;
        }

        motivo = null;
        return true;
    }

    private bool IntentarConstruirRuta(
        ControladorTren tren,
        out List<SegmentoRuta> segmentos,
        out float longitudTotal,
        out string motivo)
    {
        segmentos = new List<SegmentoRuta>();
        longitudTotal = 0f;
        List<string> ids = tren.RutaBloquesIds;
        if (ids == null || ids.Count == 0)
        {
            motivo = "El tren no tiene bloques asignados en su ruta.";
            return false;
        }

        for (int i = 0; i < ids.Count; i++)
        {
            BloqueVia bloque = gestorRedBloques.ObtenerBloque(ids[i]);
            if (bloque == null)
            {
                motivo = $"La ruta referencia un bloque inexistente: '{ids[i]}'.";
                return false;
            }
            if (!EsFinito(bloque.LongitudMetros) || bloque.LongitudMetros <= 0f)
            {
                motivo = $"El bloque '{bloque.Id}' tiene una longitud no valida.";
                return false;
            }

            segmentos.Add(new SegmentoRuta(bloque, longitudTotal));
            longitudTotal += bloque.LongitudMetros;
        }

        if (!EsFinito(longitudTotal))
        {
            motivo = "La longitud total de la ruta no es finita.";
            return false;
        }

        motivo = null;
        return true;
    }

    private static int ObtenerIndiceNariz(List<SegmentoRuta> ruta, float posicion, int sentido)
    {
        for (int i = 0; i < ruta.Count; i++)
        {
            SegmentoRuta segmento = ruta[i];
            if (sentido > 0)
            {
                if (posicion >= segmento.Inicio &&
                    (posicion < segmento.Fin || (i == ruta.Count - 1 && posicion <= segmento.Fin)))
                    return i;
            }
            else if ((posicion > segmento.Inicio && posicion <= segmento.Fin) ||
                     (i == 0 && posicion == segmento.Inicio))
            {
                return i;
            }
        }

        return -1;
    }

    private AutorizacionMovimiento DenegarPorDatosInvalidos(ControladorTren tren, string motivo)
    {
        conflictosActivos.Remove(tren.Id);
        CrearPropuestaSimple(tren, TipoPropuestaCTC.ReprogramarSalida, null, motivo);
        return new AutorizacionMovimiento(false, 0f, 0f, null, motivo);
    }

    private AutorizacionMovimiento DenegarPorRutaInvalida(ControladorTren tren, string motivo)
    {
        conflictosActivos.Remove(tren.Id);
        CrearPropuestaSimple(tren, TipoPropuestaCTC.ReprogramarSalida, null, motivo);
        return new AutorizacionMovimiento(false, 0f, 0f, null, motivo);
    }

    private void RevocarAutorizaciones(string motivo)
    {
        List<ControladorTren> activos = new List<ControladorTren>(trenes.Values);
        for (int i = 0; i < activos.Count; i++)
        {
            ControladorTren tren = activos[i];
            if (tren == null)
                continue;

            AutorizacionMovimiento autorizacion =
                new AutorizacionMovimiento(false, 0f, 0f, null, motivo);
            autorizaciones[tren.Id] = autorizacion;
            OnAutorizacionEmitida?.Invoke(tren, autorizacion);
        }
    }

    private void NotificarConflicto(ControladorTren tren, string bloqueId, string motivo)
    {
        string firma = $"{bloqueId}|{motivo}";
        if (conflictosActivos.TryGetValue(tren.Id, out string conflictoAnterior) &&
            string.Equals(conflictoAnterior, firma, StringComparison.Ordinal))
            return;

        conflictosActivos[tren.Id] = firma;
        OnConflictoDetectado?.Invoke(tren, bloqueId, motivo);
    }

    private void CrearPropuesta(
        ControladorTren tren,
        BloqueVia bloqueLimitante,
        BloqueVia ultimoApartaderoLibre,
        string motivo)
    {
        TipoPropuestaCTC tipo;
        if (bloqueLimitante != null && bloqueLimitante.Estado == EstadoBloque.Averiado)
            tipo = TipoPropuestaCTC.DesviarPorRutaAlternativa;
        else if (ultimoApartaderoLibre != null)
            tipo = TipoPropuestaCTC.CederPasoEnApartadero;
        else if (tren.PosicionNarizMetros <= 0f && tren.VelocidadActualMs <= 0.01f)
            tipo = TipoPropuestaCTC.ReprogramarSalida;
        else
            tipo = TipoPropuestaCTC.EsperarEnSenal;

        CrearPropuestaSimple(
            tren,
            tipo,
            bloqueLimitante != null ? bloqueLimitante.Id : null,
            motivo);
    }

    private void CrearPropuestaSimple(
        ControladorTren tren,
        TipoPropuestaCTC tipo,
        string bloqueId,
        string motivo)
    {
        string firma = $"{tipo}|{bloqueId}|{motivo}";
        if (propuestasActivas.TryGetValue(tren.Id, out string propuestaAnterior) &&
            string.Equals(propuestaAnterior, firma, StringComparison.Ordinal))
            return;

        propuestasActivas[tren.Id] = firma;
        OnPropuestaCreada?.Invoke(
            tren,
            new PropuestaCTC(tren.Id, tipo, bloqueId, motivo, cicloActual));
    }

    private void InformarErrorUnaVez(string clave, string mensaje)
    {
        if (erroresInformados.Add(clave))
            Debug.LogError(mensaje, this);
    }

    private static bool EsFinito(float valor)
    {
        return !float.IsNaN(valor) && !float.IsInfinity(valor);
    }
}

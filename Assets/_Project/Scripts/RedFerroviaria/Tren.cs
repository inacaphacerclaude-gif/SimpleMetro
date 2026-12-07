using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(CamaraTren))]
public class Tren : MonoBehaviour
{
    [Header("Especificaciones Locomotora Eléctrica")]
    public string modeloLocomotora = "Eléctrica Estándar";
    public float velocidadMaxima = ConfiguracionEscala.VelocidadMaximaEstandar;
    public float aceleracion = ConfiguracionEscala.AceleracionEstandar;
    public float tiempoEsperaEstacion = 5f;
    public float tiempoEsperaTerminal = 15f;

    [Header("Convoy Push-Pull")]
    [SerializeField] private GameObject prefabLocomotora;
    [SerializeField] private GameObject prefabVagonPasajeros;
    [SerializeField] private GameObject prefabConector;
    [SerializeField] private int cantidadVagones = 1;
    [SerializeField] private float largoLocomotora = 22f;
    [SerializeField] private float largoVagon = 20f;
    [Tooltip("Espacio libre entre dos coches, donde va el conector/fuelle (m)")]
    [SerializeField] private float separacionAcople = ConfiguracionEscala.SeparacionAcopleModulos;
    [Tooltip("1 = unidad simple (cabina + vagones + cabina). 2 = dos unidades acopladas (unidad doble).")]
    [Range(1, 3)]
    [SerializeField] private int unidadesAcopladas = 1;
    [Tooltip("Espacio entre dos unidades acopladas (cabina con cabina), sin fuelle (m)")]
    [SerializeField] private float separacionEntreUnidades = ConfiguracionEscala.SeparacionEntreUnidades;
    // Obsoleto: los modelos ya no se estiran. Se conserva para no perder datos serializados
    // en escenas antiguas. Se fuerza a false en ConfigurarComposicion.
    [SerializeField, HideInInspector] private bool ajustarModelosAlLargo = false;
    [Tooltip("Posición de cada bogie respecto al centro del coche, como fracción del largo (0.35 = bogies al 70 %)")]
    [Range(0.1f, 0.49f)]
    [SerializeField] private float posicionBogies = 0.35f;

    // ---------- Ruta que se está recorriendo ----------
    private LineaFerroviaria lineaAsignada;
    private readonly List<Vector3> rutaActiva = new List<Vector3>();
    private float[] distanciasAcumuladas = new float[0];
    private float longitudTotalRuta = 0f;
    private bool rutaCircular = false;           // true: la distancia da la vuelta (líneas circulares)
    private bool enCarrilInverso;
    private bool esRutaBidireccionalReversible = false; // Punto a Punto en Vía Simple
    private int direccionMarcha = 1;             // +1 hacia fin de ruta, −1 hacia el inicio

    private readonly List<float> metrosParadasIntermedias = new List<float>();
    private readonly HashSet<int> paradasYaVisitadasEnTramo = new HashSet<int>();

    public float distanciaRecorrida = 0f;        // Distancia del CENTRO del coche de cabeza
    public float velocidadActual = 0f;
    private float temporizadorParada = 0f;
    private bool detenidoEnEstacion = false;
    private bool esperandoTurnoSalidaInicial = false;

    // ---------- Convoy ----------
    private readonly List<Transform> modulosConvoy = new List<Transform>();
    private readonly List<Transform> conectoresConvoy = new List<Transform>();
    private readonly List<int> moduloAntesDeConector = new List<int>();   // El conector i une el módulo k con k+1
    private readonly List<bool> cabinaHaciaAtras = new List<bool>();      // Cabinas que miran hacia la cola del convoy
    private readonly List<float> offsetsModulos = new List<float>();  // Distancia entre centros desde el módulo 0
    private readonly List<float> largosModulos = new List<float>();
    private readonly List<float> centrosLocalesZ = new List<float>(); // Corrección si el pivote del modelo no está centrado
    private Renderer[] renderersConvoy = new Renderer[0];
    private int indiceLocomotoraTrasera = -1;
    private float longitudTotalConvoy = 0f;
    private bool convoyInvertido = false;        // true: la cabina trasera va adelante (tras invertir la marcha)

    // ---------- Modo Vía Doble Punto a Punto (corredor con cruces en X) ----------
    private enum EstadoCorredor { EnAnden, Circulando, EnParada }
    private CorredorViaDoble corredor;
    private EstadoCorredor estadoCorredor;
    private readonly List<float> sTrayecto = new List<float>();
    private readonly List<Vector3> puntosTemporales = new List<Vector3>();
    private float signoS = 1f;
    private bool haciaFin = true;
    private TerminalCorredor terminalOrigen;
    private TerminalCorredor terminalDestino;
    private int andenOrigen = -1;
    private int andenDestino = -1;
    private bool reservaCruceOrigen;
    private bool reservaCruceDestino;
    private float tiempoEnAnden;
    private float dSalidaZonaOrigen;
    private float dEntradaZonaDestino;
    private float dSalidaZonaDestino;
    private readonly List<float> dParadasTrayecto = new List<float>();
    private readonly HashSet<int> paradasVisitadasTrayecto = new HashSet<int>();

    private static readonly List<Tren> todosLosTrenes = new List<Tren>();
    private static readonly Dictionary<GameObject, (float largo, float centroZ)> cacheMedidasPrefab =
        new Dictionary<GameObject, (float, float)>();

    public static IReadOnlyList<Tren> TodosLosTrenes => todosLosTrenes;
    public Color ColorLinea => lineaAsignada != null ? lineaAsignada.colorLinea : Color.white;
    public LineaFerroviaria LineaAsignada => lineaAsignada;
    public bool EsperandoEnAnden => corredor != null && estadoCorredor == EstadoCorredor.EnAnden;
    public float VelocidadKmh => velocidadActual * ConfiguracionEscala.VelocimetroKmhPorUnidad;
    public float VelocidadMaximaKmh => velocidadMaxima * ConfiguracionEscala.VelocimetroKmhPorUnidad;
    public float distanciaFrenado => CalcularDistanciaFrenado(velocidadActual);
    public float LongitudConvoy => longitudTotalConvoy;
    public bool ConvoyInvertido => convoyInvertido;
    public bool EnCorredor => corredor != null;

    public float ProgresoRecorrido
    {
        get
        {
            if (longitudTotalRuta <= 0.001f) return 0f;
            return Mathf.Clamp01(distanciaRecorrida / longitudTotalRuta);
        }
    }

    public float DistanciaPrudente
    {
        get
        {
            float desaceleracion = Desaceleracion;
            if (velocidadMaximaCache != velocidadMaxima ||
                desaceleracionCache != desaceleracion ||
                longitudConvoyCache != longitudTotalConvoy)
            {
                velocidadMaximaCache = velocidadMaxima;
                desaceleracionCache = desaceleracion;
                longitudConvoyCache = longitudTotalConvoy;
                distanciaPrudenteCache = Mathf.Max(
                    ConfiguracionEscala.DistanciaPrudenteBase,
                    CalcularDistanciaFrenado(velocidadMaxima) + longitudTotalConvoy + ConfiguracionEscala.MargenSeguridadTrenes);
            }
            return distanciaPrudenteCache;
        }
    }

    public string SiguienteParadaNombre
    {
        get
        {
            if (lineaAsignada == null || lineaAsignada.paradas.Count < 2) return "—";
            if (corredor != null)
            {
                if (estadoCorredor == EstadoCorredor.EnAnden && terminalOrigen != null)
                    return terminalOrigen.nombre.Replace("Terminal ", "");
                if (terminalDestino != null)
                    return terminalDestino.nombre.Replace("Terminal ", "");
                return "—";
            }
            return lineaAsignada.paradas[lineaAsignada.paradas.Count - 1].nombreEstacion;
        }
    }

    public string EstadoTexto
    {
        get
        {
            if (esperandoTurnoSalidaInicial) return "Esperando turno";
            if (detenidoEnEstacion) return "En estación";
            if (corredor != null)
            {
                switch (estadoCorredor)
                {
                    case EstadoCorredor.EnAnden: return "En andén";
                    case EstadoCorredor.EnParada: return "En parada";
                    case EstadoCorredor.Circulando: return andenDestino >= 0 ? "En marcha" : "Aproximando";
                }
            }
            return velocidadActual > 0.1f ? "En marcha" : "Detenido";
        }
    }

    private float Desaceleracion => Mathf.Max(0.5f, aceleracion * 0.7f);
    private float SemiLargoCabeza => (largosModulos.Count > 0 ? largosModulos[IndiceCabeza] : largoLocomotora) * 0.5f;
    private int IndiceCabeza => convoyInvertido ? indiceLocomotoraTrasera : 0;
    private float LargoEntreCentros => indiceLocomotoraTrasera >= 0 ? offsetsModulos[indiceLocomotoraTrasera] : 0f;

    private float distanciaPrudenteCache;
    private float velocidadMaximaCache = -1f;
    private float desaceleracionCache = -1f;
    private float longitudConvoyCache = -1f;

    public void ConfigurarConvoy(
        GameObject locomotora,
        GameObject vagonPasajeros,
        GameObject conector,
        int vagones,
        float largoLoco,
        float largoVagonConfigurado,
        float separacionEntreModulos)
    {
        prefabLocomotora = locomotora;
        prefabVagonPasajeros = vagonPasajeros;
        prefabConector = conector;
        cantidadVagones = Mathf.Max(0, vagones);
        largoLocomotora = largoLoco > 1f ? largoLoco : 22f;
        largoVagon = largoVagonConfigurado > 1f ? largoVagonConfigurado : 20f;
        separacionAcople = Mathf.Max(0f, separacionEntreModulos);
    }

    /// <summary>Unidades acopladas (1 = simple, 2 = doble) y si los modelos se escalan al largo configurado.</summary>
    public void ConfigurarComposicion(int unidades, float separacionUnidades, bool ajustarAlLargo)
    {
        unidadesAcopladas = Mathf.Clamp(unidades, 1, 3);
        separacionEntreUnidades = Mathf.Max(0f, separacionUnidades);
        if (ajustarAlLargo != ajustarModelosAlLargo)
            ajustarModelosAlLargo = ajustarAlLargo; // Nunca se aplica, pero mantiene el campo "usado".
        ajustarModelosAlLargo = false;
    }

    /// <summary>Largo total de un tren con esta composición (sirve para validar andenes antes de crear trenes).</summary>
    public static float CalcularLargoTotal(
        float largoCabina, float largoCoche, int vagones, int unidades, float separacionAcople, float separacionUnidades)
    {
        unidades = Mathf.Max(1, unidades);
        vagones = Mathf.Max(0, vagones);
        float largoUnidad = 2f * largoCabina + vagones * largoCoche + (vagones + 1) * separacionAcople;
        return unidades * largoUnidad + (unidades - 1) * separacionUnidades;
    }

    void OnEnable() => todosLosTrenes.Add(this);

    void OnDisable()
    {
        todosLosTrenes.Remove(this);
        if (corredor != null)
        {
            corredor.trenes.Remove(this);
            corredor.terminalInicio.LiberarTodo(this);
            corredor.terminalFin.LiberarTodo(this);
            corredor = null;
        }
    }

    // =====================================================================
    //  INICIALIZACIÓN
    // =====================================================================

    /// <summary>Líneas circulares y Punto a Punto de vía simple.</summary>
    public void Inicializar(LineaFerroviaria linea, Color colorTren, bool usarCarrilInverso = false, bool esperarTurnoInicial = false)
    {
        lineaAsignada = linea;
        enCarrilInverso = usarCarrilInverso &&
                          linea.puntosRutaFisicaInversa != null &&
                          linea.puntosRutaFisicaInversa.Count >= 2;

        rutaActiva.Clear();
        rutaActiva.AddRange(enCarrilInverso ? linea.puntosRutaFisicaInversa : linea.puntosRutaFisica);

        esRutaBidireccionalReversible = linea.tipo == TipoLinea.PuntoAPunto && !linea.esViaDoble;
        rutaCircular = !esRutaBidireccionalReversible;
        direccionMarcha = 1;

        PrecalcularDistanciasRuta();
        CrearConvoy(colorTren);
        ProyectarParadasIntermediasEnRuta();

        // Arrancar con todo el convoy dentro de la vía
        float posInicialCabeza = esRutaBidireccionalReversible
            ? Mathf.Min(longitudTotalRuta, Mathf.Max(0f, longitudTotalConvoy - SemiLargoCabeza))
            : 0f;

        distanciaRecorrida = posInicialCabeza;
        esperandoTurnoSalidaInicial = esperarTurnoInicial;

        if (esperandoTurnoSalidaInicial)
            MostrarConvoy(false);
        else
            PosicionarEnRuta(distanciaRecorrida);
    }

    /// <summary>Línea Punto a Punto en vía doble. Devuelve false si no hay andén libre.</summary>
    public bool InicializarEnCorredor(LineaFerroviaria linea, CorredorViaDoble corredorLinea, Color colorTren)
    {
        if (corredorLinea == null || !corredorLinea.HayAndenLibre(out TerminalCorredor terminal, out int anden))
            return false;

        lineaAsignada = linea;
        corredor = corredorLinea;
        rutaCircular = false;
        esRutaBidireccionalReversible = false;
        direccionMarcha = 1;

        CrearConvoy(colorTren);
        corredor.trenes.Add(this);

        terminal.OcuparAnden(this, anden);
        haciaFin = terminal == corredor.terminalInicio;
        convoyInvertido = false;
        IniciarTrayectoDesdeAnden(terminal, anden);

        // El primer tren sale pronto; no hace falta esperar la parada completa
        tiempoEnAnden = tiempoEsperaTerminal * 0.7f;
        PosicionarEnRuta(distanciaRecorrida);
        return true;
    }

    private void PrecalcularDistanciasRuta()
    {
        int n = rutaActiva.Count;
        distanciasAcumuladas = new float[n];
        longitudTotalRuta = 0f;
        for (int i = 1; i < n; i++)
        {
            longitudTotalRuta += DistanciaHorizontal(rutaActiva[i - 1], rutaActiva[i]);
            distanciasAcumuladas[i] = longitudTotalRuta;
        }
    }

    private void ProyectarParadasIntermediasEnRuta()
    {
        metrosParadasIntermedias.Clear();
        if (lineaAsignada == null || lineaAsignada.paradas.Count == 0) return;

        for (int p = 0; p < lineaAsignada.paradas.Count; p++)
        {
            if (lineaAsignada.tipo == TipoLinea.PuntoAPunto &&
                (p == 0 || p == lineaAsignada.paradas.Count - 1))
                continue;

            Estacion est = lineaAsignada.paradas[p];
            if (est == null) continue;

            Vector3 posEst = est.PuntoVia;
            for (int i = 1; i < rutaActiva.Count - 1; i++)
            {
                float dPrev = DistanciaHorizontal(rutaActiva[i - 1], posEst);
                float dCurr = DistanciaHorizontal(rutaActiva[i], posEst);
                float dNext = DistanciaHorizontal(rutaActiva[i + 1], posEst);

                if (dCurr <= dPrev && dCurr <= dNext && dCurr < 3.0f)
                {
                    float metroExacto = distanciasAcumuladas[i];
                    if (!metrosParadasIntermedias.Exists(m => Mathf.Abs(m - metroExacto) < 4.0f))
                        metrosParadasIntermedias.Add(metroExacto);
                }
            }
        }
        metrosParadasIntermedias.Sort();
    }

    // =====================================================================
    //  UPDATE
    // =====================================================================

    void Update()
    {
        if (modulosConvoy.Count == 0 || rutaActiva.Count < 2 || longitudTotalRuta <= 0.1f) return;

        if (corredor != null)
        {
            ActualizarCorredor(Time.deltaTime);
            return;
        }

        ActualizarRutaClasica();
    }

    // ---------------------------------------------------------------------
    //  Vía doble Punto a Punto: andén → cruce → vía principal → cruce → andén → invertir marcha
    // ---------------------------------------------------------------------
    private void ActualizarCorredor(float dt)
    {
        if (estadoCorredor == EstadoCorredor.EnAnden)
        {
            tiempoEnAnden += dt;
            if (terminalOrigen.IntentarSalir(this, tiempoEnAnden, tiempoEsperaTerminal))
            {
                reservaCruceOrigen = true;
                estadoCorredor = EstadoCorredor.Circulando;
            }
            return;
        }

        if (estadoCorredor == EstadoCorredor.EnParada)
        {
            temporizadorParada -= dt;
            if (temporizadorParada <= 0f)
                estadoCorredor = EstadoCorredor.Circulando;
            return;
        }

        float nariz = distanciaRecorrida + SemiLargoCabeza;
        float cola = distanciaRecorrida - longitudTotalConvoy + SemiLargoCabeza;
        float velocidadObjetivo = velocidadMaxima;
        float limiteDuro = longitudTotalRuta;

        // 1. Cuando la cola deja atrás el cruce de salida, se liberan el andén y el cruce de origen
        if (reservaCruceOrigen && cola > dSalidaZonaOrigen + 1f)
        {
            terminalOrigen.LiberarTodo(this);
            reservaCruceOrigen = false;
        }

        // 2. Pedir andén en la terminal de destino antes de llegar al cruce
        if (andenDestino < 0)
        {
            float distanciaHastaCruce = dEntradaZonaDestino - 3f - nariz;
            float distanciaAviso = velocidadActual * velocidadActual / (2f * Desaceleracion) + 40f;
            if (distanciaHastaCruce < distanciaAviso)
            {
                // Si otro tren va delante hacia la misma terminal y aún no tiene andén, le toca primero
                int anden = HayTrenDelanteSinAnden() ? -1 : terminalDestino.SolicitarEntrada(this);
                if (anden >= 0)
                {
                    andenDestino = anden;
                    reservaCruceDestino = true;
                    if (anden != 0)
                        ReconstruirTrayecto(); // Cambia solo la parte del cruce en adelante
                }
                else
                {
                    // Señal en rojo: esperar antes del cruce
                    velocidadObjetivo = Mathf.Min(velocidadObjetivo, VelocidadParaDetenerseEn(distanciaHastaCruce));
                    limiteDuro = Mathf.Min(limiteDuro, distanciaRecorrida + Mathf.Max(0f, distanciaHastaCruce));
                }
            }
        }
        else if (reservaCruceDestino && cola > dSalidaZonaDestino + 1f)
        {
            terminalDestino.LiberarCruce(this);
            reservaCruceDestino = false;
        }

        // 3. Frenar para quedar en el tope del andén
        velocidadObjetivo = Mathf.Min(velocidadObjetivo, VelocidadParaDetenerseEn(longitudTotalRuta - distanciaRecorrida));

        // 4. Estaciones intermedias (el centro del convoy queda en el centro del andén)
        for (int i = 0; i < dParadasTrayecto.Count; i++)
        {
            if (paradasVisitadasTrayecto.Contains(i)) continue;
            float faltante = dParadasTrayecto[i] - distanciaRecorrida;
            if (faltante < -0.5f) continue;

            if (faltante <= 0.03f)
            {
                distanciaRecorrida = dParadasTrayecto[i];
                velocidadActual = 0f;
                paradasVisitadasTrayecto.Add(i);
                temporizadorParada = tiempoEsperaEstacion;
                estadoCorredor = EstadoCorredor.EnParada;
                PosicionarEnRuta(distanciaRecorrida);
                return;
            }
            velocidadObjetivo = Mathf.Min(velocidadObjetivo, VelocidadParaDetenerseEn(faltante));
            limiteDuro = Mathf.Min(limiteDuro, dParadasTrayecto[i]);
            break; // Solo importa la próxima parada
        }

        // 5. Anticolisión con el tren de adelante en la misma vía y sentido
        float sNariz = SobreEje(PuntoEnDistancia(distanciaRecorrida + SemiLargoCabeza));
        foreach (Tren otro in corredor.trenes)
        {
            if (otro == this || otro.estadoCorredor == EstadoCorredor.EnAnden || otro.haciaFin != haciaFin)
                continue;

            Vector3 pColaOtro = otro.PuntoEnDistancia(
                otro.distanciaRecorrida - otro.longitudTotalConvoy + otro.SemiLargoCabeza);
            float sColaOtro = SobreEje(pColaOtro);
            float hueco = (sColaOtro - sNariz) * signoS;
            if (hueco < 0f || hueco > DistanciaPrudente) continue;

            float holgura = hueco - 10f;
            velocidadObjetivo = Mathf.Min(velocidadObjetivo, VelocidadParaDetenerseEn(holgura));
            limiteDuro = Mathf.Min(limiteDuro, distanciaRecorrida + Mathf.Max(0f, holgura));
        }

        // 6. Avanzar
        velocidadActual = Mathf.MoveTowards(velocidadActual, velocidadObjetivo, aceleracion * dt);
        distanciaRecorrida = Mathf.Min(distanciaRecorrida + velocidadActual * dt, Mathf.Max(distanciaRecorrida, limiteDuro));

        // 7. Llegada al tope: invertir la marcha (la cabina trasera pasa a ser la de cabeza)
        if (andenDestino >= 0 && distanciaRecorrida >= longitudTotalRuta - 0.03f)
        {
            distanciaRecorrida = longitudTotalRuta;
            PosicionarEnRuta(distanciaRecorrida);
            LlegarAlAnden();
            return;
        }

        PosicionarEnRuta(distanciaRecorrida);
    }

    private void LlegarAlAnden()
    {
        velocidadActual = 0f;
        if (reservaCruceDestino)
        {
            terminalDestino.LiberarCruce(this);
            reservaCruceDestino = false;
        }

        TerminalCorredor terminal = terminalDestino;
        int anden = andenDestino;
        terminal.RegistrarLlegada(this);

        haciaFin = !haciaFin;
        convoyInvertido = !convoyInvertido;
        IniciarTrayectoDesdeAnden(terminal, anden);
        tiempoEnAnden = 0f;
        PosicionarEnRuta(distanciaRecorrida);
    }

    /// <summary>Prepara el trayecto hacia la otra terminal con el tren detenido en el tope del andén.</summary>
    private void IniciarTrayectoDesdeAnden(TerminalCorredor terminal, int anden)
    {
        terminalOrigen = terminal;
        andenOrigen = anden;
        terminalDestino = haciaFin ? corredor.terminalFin : corredor.terminalInicio;
        andenDestino = -1;
        reservaCruceOrigen = false;
        reservaCruceDestino = false;
        signoS = haciaFin ? 1f : -1f;

        corredor.ConstruirTrayecto(haciaFin, andenOrigen, 0, largosModulos[0], rutaActiva, sTrayecto);
        PrecalcularDistanciasRuta();

        // La cabina que quedó en el tope es ahora la COLA: su centro está en el inicio del trayecto
        distanciaRecorrida = LargoEntreCentros;
        estadoCorredor = EstadoCorredor.EnAnden;

        dSalidaZonaOrigen = DistanciaEnS(haciaFin ? corredor.sCruceInicioB : corredor.sCruceFinA);
        dEntradaZonaDestino = DistanciaEnS(haciaFin ? corredor.sCruceFinA : corredor.sCruceInicioB);
        dSalidaZonaDestino = DistanciaEnS(haciaFin ? corredor.sCruceFinB : corredor.sCruceInicioA);

        dParadasTrayecto.Clear();
        paradasVisitadasTrayecto.Clear();
        float mitadConvoy = LargoEntreCentros * 0.5f;
        List<float> paradas = new List<float>(corredor.sParadasIntermedias);
        if (!haciaFin) paradas.Reverse();
        foreach (float sParada in paradas)
        {
            float dCabeza = DistanciaEnS(sParada) + mitadConvoy;
            if (dCabeza > dSalidaZonaOrigen && dCabeza < dEntradaZonaDestino)
                dParadasTrayecto.Add(dCabeza);
        }
    }

    private void ReconstruirTrayecto()
    {
        Vector3 posicionFisica = PuntoEnDistancia(distanciaRecorrida);
        corredor.ConstruirTrayecto(haciaFin, andenOrigen, andenDestino, largosModulos[0], puntosTemporales, sTrayecto);
        rutaActiva.Clear();
        rutaActiva.AddRange(puntosTemporales);
        PrecalcularDistanciasRuta();

        if (!PuntoMasCercanoEnPolilinea(rutaActiva, posicionFisica, out int segmento, out float t))
        {
            Debug.LogError("No se pudo reproyectar la posición del tren: el nuevo trayecto no contiene segmentos.", this);
            distanciaRecorrida = 0f;
            return;
        }

        distanciaRecorrida = Mathf.Clamp(
            Mathf.Lerp(distanciasAcumuladas[segmento], distanciasAcumuladas[segmento + 1], t),
            0f,
            longitudTotalRuta);
    }

    private bool HayTrenDelanteSinAnden()
    {
        float sMiNariz = SobreEje(PuntoEnDistancia(distanciaRecorrida + SemiLargoCabeza));
        float miCarril = haciaFin ? corredor.carrilIda : corredor.CarrilVuelta;
        foreach (Tren otro in corredor.trenes)
        {
            if (otro == this || otro.estadoCorredor == EstadoCorredor.EnAnden ||
                otro.haciaFin != haciaFin || otro.andenDestino >= 0)
                continue;

            float suCarril = otro.haciaFin ? corredor.carrilIda : corredor.CarrilVuelta;
            if (!Mathf.Approximately(suCarril, miCarril)) continue;

            float sOtraNariz = SobreEje(otro.PuntoEnDistancia(otro.distanciaRecorrida + otro.SemiLargoCabeza));
            if ((sOtraNariz - sMiNariz) * signoS > 0f)
                return true;
        }
        return false;
    }

    private float SobreEje(Vector3 posicion)
    {
        return corredor != null ? corredor.Proyectar(posicion, out _) : 0f;
    }

    private static bool PuntoMasCercanoEnPolilinea(
        List<Vector3> puntos, Vector3 posicion, out int indiceSegmento, out float proporcion)
    {
        indiceSegmento = 0;
        proporcion = 0f;
        if (puntos == null || puntos.Count < 2) return false;

        Vector2 punto = new Vector2(posicion.x, posicion.z);
        float menorDistancia = float.MaxValue;
        for (int i = 0; i < puntos.Count - 1; i++)
        {
            Vector2 inicio = new Vector2(puntos[i].x, puntos[i].z);
            Vector2 tramo = new Vector2(puntos[i + 1].x - puntos[i].x, puntos[i + 1].z - puntos[i].z);
            float largoCuadrado = tramo.sqrMagnitude;
            float t = largoCuadrado > 0.000001f
                ? Mathf.Clamp01(Vector2.Dot(punto - inicio, tramo) / largoCuadrado)
                : 0f;
            float distanciaCuadrada = (inicio + tramo * t - punto).sqrMagnitude;
            if (distanciaCuadrada >= menorDistancia) continue;

            menorDistancia = distanciaCuadrada;
            indiceSegmento = i;
            proporcion = t;
        }
        return true;
    }

    private float VelocidadParaDetenerseEn(float distancia)
    {
        if (distancia <= 0.02f) return 0f;
        float distanciaUtil = Mathf.Max(0f, distancia - ConfiguracionEscala.MargenFrenado);
        return Mathf.Min(velocidadMaxima, Mathf.Max(0.6f, Mathf.Sqrt(2f * Desaceleracion * distanciaUtil)));
    }

    private float CalcularDistanciaFrenado(float velocidad)
    {
        float velocidadPositiva = Mathf.Max(0f, velocidad);
        return velocidadPositiva * velocidadPositiva / (2f * Desaceleracion) +
               ConfiguracionEscala.MargenFrenado;
    }

    /// <summary>Distancia sobre el trayecto actual correspondiente a una coordenada s del eje.</summary>
    private float DistanciaEnS(float s)
    {
        int n = sTrayecto.Count;
        if (n < 2) return 0f;

        float clave = (s - sTrayecto[0]) * signoS;
        if (clave <= 0f) return clave;

        float claveFinal = (sTrayecto[n - 1] - sTrayecto[0]) * signoS;
        if (clave >= claveFinal) return longitudTotalRuta + (clave - claveFinal);

        int bajo = 0, alto = n - 2;
        while (bajo < alto)
        {
            int medio = (bajo + alto + 1) / 2;
            if ((sTrayecto[medio] - sTrayecto[0]) * signoS <= clave) bajo = medio;
            else alto = medio - 1;
        }

        float c0 = (sTrayecto[bajo] - sTrayecto[0]) * signoS;
        float c1 = (sTrayecto[bajo + 1] - sTrayecto[0]) * signoS;
        float t = c1 - c0 > 0.0001f ? (clave - c0) / (c1 - c0) : 0f;
        return Mathf.Lerp(distanciasAcumuladas[bajo], distanciasAcumuladas[bajo + 1], t);
    }

    /// <summary>Coordenada s del eje en una distancia del trayecto actual.</summary>
    private float SEnDistancia(float d)
    {
        int n = sTrayecto.Count;
        if (n < 2) return 0f;
        if (d <= 0f) return sTrayecto[0] + d * signoS;
        if (d >= longitudTotalRuta) return sTrayecto[n - 1] + (d - longitudTotalRuta) * signoS;

        int i = CorredorViaDoble.BuscarSegmento(distanciasAcumuladas, d);
        float largo = distanciasAcumuladas[i + 1] - distanciasAcumuladas[i];
        float t = largo > 0.0001f ? (d - distanciasAcumuladas[i]) / largo : 0f;
        return Mathf.Lerp(sTrayecto[i], sTrayecto[i + 1], t);
    }

    // ---------------------------------------------------------------------
    //  Líneas circulares y vía simple Punto a Punto (lógica original)
    // ---------------------------------------------------------------------
    private void ActualizarRutaClasica()
    {
        // 0. Cola de salida inicial
        if (esperandoTurnoSalidaInicial)
        {
            if (EstaDespejadoElInicioParaSalir())
            {
                esperandoTurnoSalidaInicial = false;
                MostrarConvoy(true);
                PosicionarEnRuta(distanciaRecorrida);
            }
            return;
        }

        // 1. Espera en estación o inversión en extremo de Vía Simple
        if (detenidoEnEstacion)
        {
            temporizadorParada -= Time.deltaTime;
            if (temporizadorParada <= 0f)
                detenidoEnEstacion = false;
            return;
        }

        float velocidadObjetivo = velocidadMaxima;
        float distanciaFrenadoActual = CalcularDistanciaFrenado(velocidadActual);
        Vector3 frenteActual = direccionMarcha >= 0 ? transform.forward : -transform.forward;
        Vector3 posCabezaActiva = direccionMarcha >= 0
            ? modulosConvoy[0].position
            : modulosConvoy[indiceLocomotoraTrasera].position;
        Vector3 posPlana = new Vector3(posCabezaActiva.x, 0f, posCabezaActiva.z);

        // 2. Anticolisión
        foreach (var otro in todosLosTrenes)
        {
            if (otro == this || otro.corredor != null || otro.esperandoTurnoSalidaInicial ||
                otro.lineaAsignada != lineaAsignada ||
                otro.enCarrilInverso != enCarrilInverso ||
                otro.direccionMarcha != direccionMarcha)
                continue;

            Vector3 otroPosPlana = new Vector3(otro.transform.position.x, 0f, otro.transform.position.z);
            float dist3D = Vector3.Distance(posPlana, otroPosPlana);
            Vector3 dirHaciaOtro = otroPosPlana - posPlana;

            if (dirHaciaOtro.sqrMagnitude > 0.0001f)
            {
                float frente = Vector3.Dot(frenteActual, dirHaciaOtro.normalized);
                if (frente > 0.65f && dist3D < DistanciaPrudente)
                {
                    float distMinimaParada = longitudTotalConvoy + 6.0f;
                    if (dist3D <= distMinimaParada)
                        velocidadObjetivo = 0f;
                    else
                    {
                        float factor = Mathf.InverseLerp(distMinimaParada, DistanciaPrudente, dist3D);
                        velocidadObjetivo = Mathf.Min(velocidadObjetivo, Mathf.Lerp(0f, velocidadMaxima, factor));
                    }
                }
            }
        }

        // 3. Push-Pull en los extremos de Vía Simple
        if (esRutaBidireccionalReversible)
        {
            float semiCabeza = SemiLargoCabeza;
            if (direccionMarcha == 1)
            {
                float distFaltanteFin = (longitudTotalRuta - semiCabeza) - distanciaRecorrida;
                if (distFaltanteFin <= 0.35f)
                {
                    distanciaRecorrida = Mathf.Max(0f, longitudTotalRuta - semiCabeza);
                    PosicionarEnRuta(distanciaRecorrida);
                    velocidadActual = 0f;
                    detenidoEnEstacion = true;
                    temporizadorParada = tiempoEsperaEstacion;
                    direccionMarcha = -1;
                    paradasYaVisitadasEnTramo.Clear();
                    return;
                }
                else if (distFaltanteFin < distanciaFrenadoActual)
                {
                    velocidadObjetivo = Mathf.Min(velocidadObjetivo, VelocidadParaDetenerseEn(distFaltanteFin));
                }
            }
            else
            {
                float limiteInicio = Mathf.Min(longitudTotalRuta, LargoEntreCentros + semiCabeza);
                float distFaltanteInicio = distanciaRecorrida - limiteInicio;
                if (distFaltanteInicio <= 0.35f)
                {
                    distanciaRecorrida = limiteInicio;
                    PosicionarEnRuta(distanciaRecorrida);
                    velocidadActual = 0f;
                    detenidoEnEstacion = true;
                    temporizadorParada = tiempoEsperaEstacion;
                    direccionMarcha = 1;
                    paradasYaVisitadasEnTramo.Clear();
                    return;
                }
                else if (distFaltanteInicio < distanciaFrenadoActual)
                {
                    velocidadObjetivo = Mathf.Min(velocidadObjetivo, VelocidadParaDetenerseEn(distFaltanteInicio));
                }
            }
        }

        // 4. Paradas en estaciones intermedias
        float posCentroConvoy = distanciaRecorrida - LargoEntreCentros * 0.5f;
        for (int i = 0; i < metrosParadasIntermedias.Count; i++)
        {
            if (paradasYaVisitadasEnTramo.Contains(i)) continue;

            float distFaltante = (metrosParadasIntermedias[i] - posCentroConvoy) * direccionMarcha;
            if (distFaltante >= -0.5f && distFaltante <= distanciaFrenadoActual)
            {
                if (distFaltante <= 0.35f)
                {
                    distanciaRecorrida = metrosParadasIntermedias[i] + LargoEntreCentros * 0.5f;
                    PosicionarEnRuta(distanciaRecorrida);
                    velocidadActual = 0f;
                    detenidoEnEstacion = true;
                    temporizadorParada = tiempoEsperaEstacion;
                    paradasYaVisitadasEnTramo.Add(i);
                    return;
                }
                velocidadObjetivo = Mathf.Min(velocidadObjetivo, VelocidadParaDetenerseEn(distFaltante));
            }
        }

        // 5. Mover
        velocidadActual = Mathf.MoveTowards(velocidadActual, velocidadObjetivo, aceleracion * Time.deltaTime);
        distanciaRecorrida += velocidadActual * Time.deltaTime * direccionMarcha;

        if (rutaCircular && distanciaRecorrida >= longitudTotalRuta)
        {
            distanciaRecorrida -= longitudTotalRuta;
            paradasYaVisitadasEnTramo.Clear();
        }

        PosicionarEnRuta(distanciaRecorrida);
    }

    // =====================================================================
    //  POSICIONAMIENTO DEL CONVOY (bogies + conectores)
    // =====================================================================

    private void PosicionarEnRuta(float distCabeza)
    {
        // El objeto raíz sigue al coche de cabeza (lo usan la cámara y la anticolisión clásica)
        Vector3 pDel = PuntoEnDistancia(distCabeza + 1f);
        Vector3 pTras = PuntoEnDistancia(distCabeza - 1f);
        Vector3 dirRaiz = pDel - pTras;
        dirRaiz.y = 0f;
        transform.position = (pDel + pTras) * 0.5f;
        if (dirRaiz.sqrMagnitude > 0.0001f)
            transform.rotation = Quaternion.LookRotation(dirRaiz.normalized, Vector3.up);

        for (int i = 0; i < modulosConvoy.Count; i++)
        {
            float distCentro = DistanciaCentroModulo(distCabeza, i);
            // Cada cabina mira hacia afuera de SU unidad; si el convoy va invertido, todo gira 180°.
            bool mirarHaciaAtras = cabinaHaciaAtras[i] != convoyInvertido;
            ColocarModulo(i, distCentro, mirarHaciaAtras);
        }

        for (int c = 0; c < conectoresConvoy.Count; c++)
        {
            int i = moduloAntesDeConector[c];
            float dA = DistanciaCentroModulo(distCabeza, i);
            float dB = DistanciaCentroModulo(distCabeza, i + 1);
            float signo = dA >= dB ? 1f : -1f;

            Vector3 caraA = PuntoEnDistancia(dA - signo * largosModulos[i] * 0.5f);
            Vector3 caraB = PuntoEnDistancia(dB + signo * largosModulos[i + 1] * 0.5f);

            Vector3 centroFuelle = (caraA + caraB) * 0.5f;
            if (prefabConector == null) centroFuelle.y += 2.025f;

            Vector3 eje = caraA - caraB;
            Quaternion rotacion = eje.sqrMagnitude > 0.0001f
                ? Quaternion.LookRotation(eje.normalized, Vector3.up)
                : conectoresConvoy[c].rotation;
            conectoresConvoy[c].SetPositionAndRotation(centroFuelle, rotacion);
        }
    }

    private float DistanciaCentroModulo(float distCabeza, int indice)
    {
        return convoyInvertido
            ? distCabeza - (LargoEntreCentros - offsetsModulos[indice])
            : distCabeza - offsetsModulos[indice];
    }

    /// <summary>
    /// Cada coche se apoya en DOS bogies sobre la vía y se orienta según la línea que los une.
    /// Así gira de forma gradual en curvas y cambios de vía, en vez de saltar de ángulo en cada punto.
    /// </summary>
    private void ColocarModulo(int i, float distCentro, bool mirarHaciaAtras)
    {
        float separacionBogie = largosModulos[i] * posicionBogies;
        Vector3 bogieDelantero = PuntoEnDistancia(distCentro + separacionBogie);
        Vector3 bogieTrasero = PuntoEnDistancia(distCentro - separacionBogie);

        Vector3 direccion = bogieDelantero - bogieTrasero;
        Quaternion rotacion;
        if (direccion.sqrMagnitude > 0.0001f)
        {
            rotacion = Quaternion.LookRotation(direccion.normalized, Vector3.up);
            if (mirarHaciaAtras)
                rotacion *= Quaternion.Euler(0f, 180f, 0f);
        }
        else
        {
            rotacion = modulosConvoy[i].rotation;
        }

        Vector3 centro = (bogieDelantero + bogieTrasero) * 0.5f;
        Vector3 correccionPivote = rotacion * new Vector3(0f, 0f, centrosLocalesZ[i]);
        modulosConvoy[i].SetPositionAndRotation(centro - correccionPivote, rotacion);
    }

    /// <summary>Punto de la ruta a cierta distancia; fuera de los extremos se prolonga en línea recta.</summary>
    private Vector3 PuntoEnDistancia(float d)
    {
        int n = rutaActiva.Count;
        if (n == 0) return transform.position;
        if (n == 1 || longitudTotalRuta <= 0.0001f) return rutaActiva[0];

        if (rutaCircular)
            d = Mathf.Repeat(d, longitudTotalRuta);
        else if (d <= 0f)
            return rutaActiva[0] + DireccionExtremo(true) * d;
        else if (d >= longitudTotalRuta)
            return rutaActiva[n - 1] + DireccionExtremo(false) * (d - longitudTotalRuta);

        int i = CorredorViaDoble.BuscarSegmento(distanciasAcumuladas, d);
        float largo = distanciasAcumuladas[i + 1] - distanciasAcumuladas[i];
        float t = largo > 0.0001f ? (d - distanciasAcumuladas[i]) / largo : 0f;
        return Vector3.Lerp(rutaActiva[i], rutaActiva[i + 1], t);
    }

    private Vector3 DireccionExtremo(bool inicio)
    {
        int n = rutaActiva.Count;
        if (inicio)
        {
            for (int i = 1; i < n; i++)
            {
                Vector3 v = rutaActiva[i] - rutaActiva[0];
                v.y = 0f;
                if (v.sqrMagnitude > 0.01f) return v.normalized;
            }
        }
        else
        {
            for (int i = n - 2; i >= 0; i--)
            {
                Vector3 v = rutaActiva[n - 1] - rutaActiva[i];
                v.y = 0f;
                if (v.sqrMagnitude > 0.01f) return v.normalized;
            }
        }
        return Vector3.forward;
    }

    // =====================================================================
    //  CREACIÓN DEL CONVOY
    // =====================================================================

    private void CrearConvoy(Color color)
    {
        if (modulosConvoy.Count > 0) return;

        // Cada unidad = cabina + vagones + cabina. En unidad doble las cabinas del medio quedan enfrentadas.
        List<bool> finDeUnidad = new List<bool>();
        for (int u = 1; u <= unidadesAcopladas; u++)
        {
            AgregarModulo(prefabLocomotora, $"U{u}_Cabina_A", largoLocomotora, color, false);
            finDeUnidad.Add(false);
            for (int i = 0; i < cantidadVagones; i++)
            {
                AgregarModulo(prefabVagonPasajeros, $"U{u}_Coche_{i + 1}", largoVagon, color, false);
                finDeUnidad.Add(false);
            }
            AgregarModulo(prefabLocomotora, $"U{u}_Cabina_B", largoLocomotora, color, true);
            finDeUnidad.Add(true);
        }

        indiceLocomotoraTrasera = modulosConvoy.Count - 1;

        // Distancias entre centros: largo de cada modelo + acople (dentro de la unidad) o separación entre unidades
        offsetsModulos.Clear();
        offsetsModulos.Add(0f);
        for (int i = 1; i < modulosConvoy.Count; i++)
        {
            float espacio = finDeUnidad[i - 1] ? separacionEntreUnidades : separacionAcople;
            offsetsModulos.Add(offsetsModulos[i - 1] + largosModulos[i - 1] * 0.5f + espacio + largosModulos[i] * 0.5f);
        }

        largoLocomotora = largosModulos[0];
        longitudTotalConvoy = LargoEntreCentros + largosModulos[0] * 0.5f + largosModulos[indiceLocomotoraTrasera] * 0.5f;

        // Fuelles solo dentro de cada unidad (entre unidades acopladas no hay pasillo)
        for (int i = 0; i < modulosConvoy.Count - 1; i++)
        {
            if (finDeUnidad[i]) continue;
            Transform fuelle = CrearModulo(
                prefabConector,
                $"Pasillo_Intercirculacion_{i + 1}",
                new Vector3(1.8f, 2.45f, separacionAcople + 0.35f),
                new Color(0.18f, 0.18f, 0.2f));
            conectoresConvoy.Add(fuelle);
            moduloAntesDeConector.Add(i);
        }

        renderersConvoy = GetComponentsInChildren<Renderer>(true);
    }

    private void AgregarModulo(GameObject prefab, string nombre, float largoRespaldo, Color color, bool cabinaMiraAtras)
    {
        Transform modulo = CrearModulo(
            prefab,
            nombre,
            new Vector3(ConfiguracionEscala.AnchoModuloTren, ConfiguracionEscala.AltoModuloTren, largoRespaldo),
            color);

        float largo;
        float centroZ;
        bool medido = prefab != null
            ? MedirPrefab(prefab, out largo, out centroZ)
            : MedirModulo(modulo, out largo, out centroZ);
        if (!medido)
        {
            largo = largoRespaldo;
            centroZ = 0f;
        }
        // Los modelos conservan siempre su tamaño original: más vagones = convoy más largo.

        modulosConvoy.Add(modulo);
        largosModulos.Add(largo);
        centrosLocalesZ.Add(centroZ);
        cabinaHaciaAtras.Add(cabinaMiraAtras);
    }

    private Transform CrearModulo(GameObject prefab, string nombre, Vector3 escalaRespaldo, Color color)
    {
        GameObject modulo;
        if (prefab != null)
            modulo = Instantiate(prefab, transform);
        else
        {
            modulo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            modulo.transform.SetParent(transform, false);
            modulo.transform.localScale = escalaRespaldo;
            Destroy(modulo.GetComponent<Collider>());
        }

        modulo.name = nombre;
        modulo.transform.localPosition = Vector3.zero;
        modulo.transform.localRotation = Quaternion.identity;

        if (prefab == null)
        {
            foreach (Renderer renderer in modulo.GetComponentsInChildren<Renderer>(true))
            {
                renderer.material.color = color;
                if (renderer.material.HasProperty("_BaseColor"))
                    renderer.material.SetColor("_BaseColor", color);
            }
        }

        return modulo.transform;
    }

    /// <summary>Largo real (eje Z local) de un prefab, midiendo sus mallas. Devuelve "respaldo" si no tiene mallas.</summary>
    public static float MedirLargoPrefab(GameObject prefab, float respaldo)
    {
        if (prefab == null) return respaldo;
        return MedirPrefab(prefab, out float largo, out _) ? largo : respaldo;
    }

    private static bool MedirPrefab(GameObject prefab, out float largo, out float centroZ)
    {
        if (prefab == null)
        {
            largo = 0f;
            centroZ = 0f;
            return false;
        }

        if (cacheMedidasPrefab.TryGetValue(prefab, out (float largo, float centroZ) medidas))
        {
            largo = medidas.largo;
            centroZ = medidas.centroZ;
            return largo > 0.5f;
        }

        bool medido = MedirModulo(prefab.transform, out largo, out centroZ);
        cacheMedidasPrefab[prefab] = medido ? (largo, centroZ) : (0f, 0f);
        return medido;
    }

    /// <summary>Mide el largo del modelo a lo largo de su eje Z local y dónde está su centro respecto al pivote.</summary>
    public static bool MedirModulo(Transform raiz, out float largo, out float centroZ)
    {
        largo = 0f;
        centroZ = 0f;
        float minZ = float.MaxValue;
        float maxZ = float.MinValue;
        Matrix4x4 aLocal = raiz.worldToLocalMatrix;

        foreach (MeshFilter filtro in raiz.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filtro.sharedMesh != null)
                AcumularLimitesZ(aLocal * filtro.transform.localToWorldMatrix, filtro.sharedMesh.bounds, ref minZ, ref maxZ);
        }
        foreach (SkinnedMeshRenderer piel in raiz.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (piel.sharedMesh != null)
                AcumularLimitesZ(aLocal * piel.transform.localToWorldMatrix, piel.sharedMesh.bounds, ref minZ, ref maxZ);
        }

        if (maxZ <= minZ) return false;

        float escalaZ = Mathf.Abs(raiz.localScale.z);
        largo = (maxZ - minZ) * escalaZ;
        centroZ = (maxZ + minZ) * 0.5f * escalaZ;
        return largo > 0.5f;
    }

    private static void AcumularLimitesZ(Matrix4x4 matriz, Bounds limites, ref float minZ, ref float maxZ)
    {
        Vector3 min = limites.min;
        Vector3 max = limites.max;
        for (int k = 0; k < 8; k++)
        {
            Vector3 esquina = new Vector3(
                (k & 1) == 0 ? min.x : max.x,
                (k & 2) == 0 ? min.y : max.y,
                (k & 4) == 0 ? min.z : max.z);
            float z = matriz.MultiplyPoint3x4(esquina).z;
            minZ = Mathf.Min(minZ, z);
            maxZ = Mathf.Max(maxZ, z);
        }
    }

    // =====================================================================
    //  UTILIDADES
    // =====================================================================

    private bool EstaDespejadoElInicioParaSalir()
    {
        Vector3 inicioPos = rutaActiva[0];
        foreach (var otro in todosLosTrenes)
        {
            if (otro == this || otro.esperandoTurnoSalidaInicial) continue;
            if (DistanciaHorizontal(inicioPos, otro.transform.position) < DistanciaPrudente)
                return false;
        }
        return true;
    }

    private void MostrarConvoy(bool visible)
    {
        foreach (Renderer renderer in renderersConvoy)
        {
            if (renderer != null)
                renderer.enabled = visible;
        }
    }

    private static float DistanciaHorizontal(Vector3 a, Vector3 b)
    {
        float dx = b.x - a.x;
        float dz = b.z - a.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }
}

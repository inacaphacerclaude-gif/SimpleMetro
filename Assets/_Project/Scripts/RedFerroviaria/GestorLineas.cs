using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;

public enum TipoLinea { PuntoAPunto, Circular }
public enum ModoHerramienta { ConstruirVias, ConstruirEstaciones, ConstruirCruces, ConstruirDesvios, TrazarLinea }

[System.Serializable]
public class LineaFerroviaria
{
    public string nombre;
    public Color colorLinea;
    public TipoLinea tipo;
    public bool esViaDoble = false;
    public int vagonesPorConvoy;
    public List<Estacion> paradas = new List<Estacion>();
    public List<Vector3> puntosRutaFisica = new List<Vector3>();
    public List<Vector3> puntosRutaFisicaInversa = new List<Vector3>();
    public List<string> bloquesRutaIds = new List<string>();
    public List<string> bloquesRutaIdsInversa = new List<string>();
    public List<float> puntosInversionMarcha = new List<float>();
    public bool cerrada = false;
    public int trenesActivos = 0;
}

[RequireComponent(typeof(ConstructorVias))]
[RequireComponent(typeof(ConstructorEstaciones))]
[RequireComponent(typeof(ConstructorCruces))]
[RequireComponent(typeof(ConstructorDesvios))]
public class GestorLineas : MonoBehaviour
{
    private const float EsperaDespachoAndenSimple = 10f;

    private sealed class DespachoPendiente
    {
        public LineaFerroviaria linea;
        public float tiempoRestante;
    }

    private sealed class ModuloConvoyDespacho
    {
        public Transform Transform;
        public float LongitudMetros;
        public float SeparacionDespues;
        public bool FinUnidad;
    }

    [Header("Estado y Economía (Modo Pruebas)")]
    public ModoHerramienta modoActual = ModoHerramienta.ConstruirVias;
    public float presupuesto = 99999999f;
    public float costoTren = 45000f;

    [Header("Convoy 3D Push-Pull")]
    [SerializeField] private GameObject prefabLocomotora;
    [SerializeField] private GameObject prefabVagonPasajeros;
    [SerializeField] private GameObject prefabConector;
    [Tooltip("Cantidad inicial de vagones para cada línea nueva")]
    [FormerlySerializedAs("vagonesPorConvoy")]
    [SerializeField] private int vagonesInicialesPorLinea = 3;
    [Tooltip("Largo de cada coche con cabina (m)")]
    [SerializeField] private float largoLocomotora = ConfiguracionEscala.LargoCabinaUnidad;
    [Tooltip("Largo de cada coche intermedio (m)")]
    [SerializeField] private float largoVagon = ConfiguracionEscala.LargoModuloTren;
    [Header("Masa y fuerza de frenado por vehículo")]
    [Tooltip("Masa de cada locomotora, en kg.")]
    [SerializeField, Min(1f)] private float masaLocomotoraKg = ConfiguracionEscala.MasaLocomotoraEstandarKg;
    [Tooltip("Fuerza de frenado de cada locomotora, en N.")]
    [SerializeField, Min(1f)] private float fuerzaFrenadoLocomotoraN = ConfiguracionEscala.FuerzaFrenadoLocomotoraEstandarN;
    [Tooltip("Masa de cada vagón, en kg.")]
    [SerializeField, Min(1f)] private float masaVagonKg = ConfiguracionEscala.MasaVagonEstandarKg;
    [Tooltip("Fuerza de frenado de cada vagón, en N.")]
    [SerializeField, Min(1f)] private float fuerzaFrenadoVagonN = ConfiguracionEscala.FuerzaFrenadoVagonEstandarN;
    [SerializeField, Min(0f)] private float velocidadMaximaLocoMs = ConfiguracionEscala.VelocidadMaximaEstandar;
    [SerializeField, Min(0f)] private float velocidadMaximaCargaMs = ConfiguracionEscala.VelocidadMaximaEstandar;
    [SerializeField] private bool requiereCatenaria = true;
    [SerializeField] private PrioridadTren prioridadServicio = PrioridadTren.Regional;
    [Tooltip("1 = unidad simple, 2 = unidad doble (dos unidades acopladas)")]
    [Range(1, 3)]
    [SerializeField] private int unidadesPorTren = 1;
    [Header("Líneas")]
    public List<LineaFerroviaria> lineas = new List<LineaFerroviaria>();
    private LineaFerroviaria lineaEnEdicion;

    private ConstructorVias constructorVias;
    private ConstructorEstaciones constructorEstaciones;
    private ConstructorCruces constructorCruces;
    private ConstructorDesvios constructorDesvios;
    private GestorRedBloques gestorRedBloques;
    private BuscadorRutasFerroviarias buscadorRutas;
    private Camera cam;
    private CamaraCenital controladorCamara;
    private Estacion estacionHoverActual;

    private LineRenderer indicadorConexionLR;
    private LineRenderer indicadorConexionInversoLR;
    private List<Vector3> puntosPreviewConexion = new List<Vector3>();
    private List<Vector3> puntosPreviewConexionInversa = new List<Vector3>();
    private List<string> bloquesPreviewConexion = new List<string>();
    private List<string> bloquesPreviewConexionInversa = new List<string>();
    private List<float> puntosPreviewInversionMarcha = new List<float>();
    private bool conexionPreviewValida = false;
    private string estadoConexionTexto = "";
    private string avisoLinea = "";   // último motivo por el que no se pudo terminar/crear una línea

    private const int MaxVagonesPorLinea = 99;
    private readonly Dictionary<Estacion, DespachoPendiente> despachosPendientes =
        new Dictionary<Estacion, DespachoPendiente>();
    private readonly Dictionary<LineaFerroviaria, List<ControladorTren>> trenesPorLinea =
        new Dictionary<LineaFerroviaria, List<ControladorTren>>();
    private readonly Dictionary<LineaFerroviaria, List<GameObject>> visualesPorLinea =
        new Dictionary<LineaFerroviaria, List<GameObject>>();
    private bool rutasRedBloquesPendientes;

    private readonly Color[] paletaColoresLineas = new Color[]
    {
        new Color(0.95f, 0.2f, 0.2f),   // Rojo
        new Color(0.15f, 0.55f, 0.95f), // Azul
        new Color(0.15f, 0.85f, 0.35f), // Verde
        new Color(0.95f, 0.75f, 0.1f),  // Amarillo
        new Color(0.75f, 0.25f, 0.9f)   // Morado
    };

    void Awake()
    {
        constructorVias = GetComponent<ConstructorVias>();
        constructorEstaciones = GetComponent<ConstructorEstaciones>();
        constructorCruces = GetComponent<ConstructorCruces>();
        constructorDesvios = GetComponent<ConstructorDesvios>();
        gestorRedBloques = GetComponent<GestorRedBloques>();
        if (gestorRedBloques == null)
            gestorRedBloques = FindFirstObjectByType<GestorRedBloques>();
        if (gestorRedBloques == null)
            gestorRedBloques = gameObject.AddComponent<GestorRedBloques>();

        if (RelojSimulacion.Instancia == null)
            gameObject.AddComponent<RelojSimulacion>();
        CentroControlTrafico centroControl = CentroControlTrafico.Instancia;
        if (centroControl == null)
            centroControl = GetComponent<CentroControlTrafico>();
        if (centroControl == null)
            centroControl = gameObject.AddComponent<CentroControlTrafico>();

        buscadorRutas = new BuscadorRutasFerroviarias(constructorVias, gestorRedBloques);
        AsegurarIndicadoresConexion();
    }

    private void OnEnable()
    {
        GestorRedBloques.OnRedBloquesModificada += MarcarRutasPendientesDeActualizacion;
        rutasRedBloquesPendientes = true;
    }

    private void OnDisable()
    {
        GestorRedBloques.OnRedBloquesModificada -= MarcarRutasPendientesDeActualizacion;
    }

    private void LateUpdate()
    {
        if (!rutasRedBloquesPendientes)
            return;

        rutasRedBloquesPendientes = false;
        RecalcularRutasLineasFinalizadas();
    }

    private void MarcarRutasPendientesDeActualizacion()
    {
        rutasRedBloquesPendientes = true;
    }

    private void RecalcularRutasLineasFinalizadas()
    {
        if (lineas == null)
            return;

        foreach (LineaFerroviaria linea in lineas)
        {
            if (linea == null || !linea.cerrada || linea.paradas == null ||
                linea.paradas.Count < 2)
                continue;

            linea.bloquesRutaIds.Clear();
            linea.bloquesRutaIdsInversa.Clear();
            bool rutaValida = AsegurarRutaBloques(linea);
            if (rutaValida)
                CrearVisualPermanenteLinea(linea);
            else
            {
                EliminarVisualPermanenteLinea(linea);
                Debug.LogWarning(
                    $"No se pudo recalcular la ruta de {linea.nombre} tras modificar la red de bloques.",
                    this);
            }

            if (!trenesPorLinea.TryGetValue(linea, out List<ControladorTren> trenesLinea))
                continue;

            for (int i = trenesLinea.Count - 1; i >= 0; i--)
            {
                ControladorTren tren = trenesLinea[i];
                if (tren == null)
                {
                    trenesLinea.RemoveAt(i);
                    continue;
                }

                tren.SincronizarConRutaActualizada();
            }
        }
    }

    void Start()
    {
        cam = Camera.main;
        if (cam != null)
            controladorCamara = cam.GetComponentInParent<CamaraCenital>();
    }

    private void AsegurarIndicadoresConexion()
    {
        if (indicadorConexionLR == null)
        {
            GameObject objInd = new GameObject("IndicadorConexionLinea");
            objInd.transform.SetParent(transform);
            indicadorConexionLR = objInd.AddComponent<LineRenderer>();
            indicadorConexionLR.startWidth = 0.35f;
            indicadorConexionLR.endWidth = 0.35f;
            indicadorConexionLR.sharedMaterial = TramoVia.MaterialLineaCompartido;
            indicadorConexionLR.enabled = false;
        }

        if (indicadorConexionInversoLR == null)
        {
            GameObject objIndInv = new GameObject("IndicadorConexionLineaInverso");
            objIndInv.transform.SetParent(transform);
            indicadorConexionInversoLR = objIndInv.AddComponent<LineRenderer>();
            indicadorConexionInversoLR.startWidth = 0.35f;
            indicadorConexionInversoLR.endWidth = 0.35f;
            indicadorConexionInversoLR.sharedMaterial = TramoVia.MaterialLineaCompartido;
            indicadorConexionInversoLR.enabled = false;
        }
    }

    private bool CursorSobreHUD(Vector2 posMouseScreen)
    {
        // La interfaz ahora es un Canvas: si el cursor está sobre cualquier elemento UI, no se construye debajo.
        return UnityEngine.EventSystems.EventSystem.current != null &&
               UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject();
    }

    private ControladorTren EncontrarTrenBajoCursor(Ray rayo)
    {
        ControladorTren trenCercano = null;
        float distanciaCercana = float.PositiveInfinity;
        CentroControlTrafico centroControl = CentroControlTrafico.Instancia;
        if (centroControl == null)
            return null;

        foreach (ControladorTren tren in centroControl.TrenesRegistrados)
        {
            if (tren == null || !tren.isActiveAndEnabled)
                continue;

            Renderer[] renderers = tren.GetComponentsInChildren<Renderer>();
            foreach (Renderer renderer in renderers)
            {
                if (!renderer.enabled)
                    continue;

                if (renderer.bounds.IntersectRay(rayo, out float distancia) && distancia < distanciaCercana)
                {
                    distanciaCercana = distancia;
                    trenCercano = tren;
                }
            }
        }

        return trenCercano;
    }

    void Update()
    {
        ActualizarDespachosPendientes(Time.deltaTime);

        var mouse = Mouse.current;
        var keyboard = Keyboard.current;
        if (cam == null) cam = Camera.main;

        if (mouse == null || cam == null) return;

        AsegurarIndicadoresConexion();

        if (keyboard != null && keyboard.tabKey.wasPressedThisFrame)
            CambiarModo();

        if (keyboard != null && keyboard.vKey.wasPressedThisFrame && modoActual == ModoHerramienta.ConstruirVias)
            constructorVias.AlternarTipoVia();

        if (keyboard != null && keyboard.bKey.wasPressedThisFrame &&
            modoActual == ModoHerramienta.ConstruirDesvios)
        {
            constructorDesvios.AlternarLado();
        }

        if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
        {
            constructorVias.CancelarConstruccion();
            constructorCruces.OcultarPreview();
            constructorDesvios.OcultarPreview();
        }

        Vector2 posMouse = mouse.position.ReadValue();
        bool sobreInterfaz = CursorSobreHUD(posMouse);

        Ray ray = cam.ScreenPointToRay(posMouse);
        bool clicEnTren = false;
        if (mouse.leftButton.wasPressedThisFrame && !sobreInterfaz && !constructorVias.EstaConstruyendo)
        {
            ControladorTren tren = EncontrarTrenBajoCursor(ray);
            if (tren != null)
            {
                if (controladorCamara == null)
                    controladorCamara = cam.GetComponentInParent<CamaraCenital>();

                if (controladorCamara != null)
                    controladorCamara.Seguir(tren.transform);
                else
                    Debug.LogError("No se encontró CamaraCenital en la cámara o en su rig.", this);

                clicEnTren = true;
            }
        }

        Plane planoSuelo = new Plane(Vector3.up, Vector3.zero);
        bool hayPuntoSuelo = planoSuelo.Raycast(ray, out float distSuelo);
        Vector3 puntoSuelo = hayPuntoSuelo ? ray.GetPoint(distSuelo) : Vector3.zero;

        if (modoActual == ModoHerramienta.ConstruirVias && hayPuntoSuelo)
        {
            OcultarIndicadoresPreview();
            if (!sobreInterfaz && !clicEnTren)
            {
                constructorVias.ActualizarPreview(puntoSuelo, presupuesto);
                if (mouse.leftButton.wasPressedThisFrame)
                    constructorVias.IntentarClickConstruccion(puntoSuelo, ref presupuesto);
            }
        }
        else if (modoActual == ModoHerramienta.ConstruirEstaciones && hayPuntoSuelo)
        {
            OcultarIndicadoresPreview();
            constructorCruces.OcultarPreview();
            if (!sobreInterfaz && !clicEnTren)
            {
                constructorEstaciones.ActualizarPreview(puntoSuelo, constructorVias, presupuesto);
                if (mouse.leftButton.wasPressedThisFrame)
                    constructorEstaciones.IntentarConstruirEstacion(ref presupuesto);
            }
        }
        else if (modoActual == ModoHerramienta.ConstruirCruces && hayPuntoSuelo)
        {
            OcultarIndicadoresPreview();
            constructorEstaciones.OcultarPreview();
            if (!sobreInterfaz && !clicEnTren)
            {
                constructorCruces.ActualizarPreview(puntoSuelo, presupuesto);
                if (mouse.leftButton.wasPressedThisFrame)
                    constructorCruces.IntentarConstruir(ref presupuesto);
            }
            else
                constructorCruces.OcultarPreview();
        }
        else if (modoActual == ModoHerramienta.ConstruirDesvios && hayPuntoSuelo)
        {
            OcultarIndicadoresPreview();
            constructorEstaciones.OcultarPreview();
            constructorCruces.OcultarPreview();
            if (!sobreInterfaz && !clicEnTren)
            {
                constructorDesvios.ActualizarPreview(puntoSuelo, presupuesto);
                if (mouse.leftButton.wasPressedThisFrame)
                    constructorDesvios.IntentarConstruir(ref presupuesto);
            }
            else
            {
                constructorDesvios.OcultarPreview();
            }
        }
        else if (modoActual == ModoHerramienta.ConstruirDesvios)
        {
            constructorDesvios.OcultarPreview();
        }
        else if (modoActual == ModoHerramienta.TrazarLinea)
        {
            // 1. Siempre calculamos sobre qué estación está el cursor (sin importar si hay suelo)
            ActualizarHoverEstaciones(puntoSuelo);

            // 2. Si estamos sobre una estación válida, IGNORAMOS el suelo y priorizamos la estación
            bool sobreEstacion = estacionHoverActual != null;

            if (!sobreInterfaz && !clicEnTren && (hayPuntoSuelo || sobreEstacion))
            {
                ActualizarPreviewConexionLinea();

                if (mouse.leftButton.wasPressedThisFrame && lineaEnEdicion != null && !lineaEnEdicion.cerrada)
                {
                    if (sobreEstacion)
                    {
                        // Forzamos la agregación a la línea
                        AgregarParadaALinea(estacionHoverActual);
                    }
                    // Si no es estación, no hacemos nada (el suelo no se usa para trazar líneas)
                }
            }
            else if (!hayPuntoSuelo && !sobreEstacion)
            {
                if (estacionHoverActual != null)
                {
                    estacionHoverActual.SetHover(false);
                    estacionHoverActual = null;
                }
                OcultarIndicadoresPreview();
            }

            if (keyboard != null && (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame))
                FinalizarComoPuntoAPunto();
        }
    }

    private void OcultarIndicadoresPreview()
    {
        if (indicadorConexionLR != null) indicadorConexionLR.enabled = false;
        if (indicadorConexionInversoLR != null) indicadorConexionInversoLR.enabled = false;
    }

    public void CambiarModo()
    {
        int cantidadModos = System.Enum.GetValues(typeof(ModoHerramienta)).Length;
        SeleccionarModo((ModoHerramienta)(((int)modoActual + 1) % cantidadModos));
    }

    public void SeleccionarModo(ModoHerramienta nuevoModo)
    {
        AsegurarIndicadoresConexion();
        constructorVias.CancelarConstruccion();
        constructorEstaciones.OcultarPreview();
        constructorCruces.OcultarPreview();
        constructorDesvios.OcultarPreview();
        OcultarIndicadoresPreview();
        puntosPreviewConexion.Clear();
        puntosPreviewConexionInversa.Clear();
        puntosPreviewInversionMarcha.Clear();
        avisoLinea = "";

        if (estacionHoverActual != null) { estacionHoverActual.SetHover(false); estacionHoverActual = null; }

        modoActual = nuevoModo;
        if (modoActual == ModoHerramienta.TrazarLinea && lineas.Count == 0)
            CrearNuevaLinea();
    }

    public void CrearNuevaLinea()
    {
        if (lineaEnEdicion != null && !lineaEnEdicion.cerrada) return;

        LimpiarSeleccionVisualEstaciones();
        avisoLinea = "";
        Color col = paletaColoresLineas[lineas.Count % paletaColoresLineas.Length];
        lineaEnEdicion = new LineaFerroviaria
        {
            nombre = $"Línea {lineas.Count + 1}",
            colorLinea = col,
            vagonesPorConvoy = Mathf.Clamp(vagonesInicialesPorLinea, 0, MaxVagonesPorLinea)
        };
        lineas.Add(lineaEnEdicion);
        modoActual = ModoHerramienta.TrazarLinea;
    }

    private void LimpiarSeleccionVisualEstaciones()
    {
        if (constructorEstaciones == null || constructorEstaciones.todasLasEstaciones == null)
            return;

        foreach (Estacion estacion in constructorEstaciones.todasLasEstaciones)
        {
            if (estacion != null)
                estacion.SetSeleccionada(false);
        }
    }

    private void ActualizarPreviewConexionLinea()
    {
        AsegurarIndicadoresConexion();

        if (lineaEnEdicion == null || lineaEnEdicion.cerrada || lineaEnEdicion.paradas.Count == 0 || estacionHoverActual == null)
        {
            OcultarIndicadoresPreview();
            puntosPreviewConexion.Clear();
            puntosPreviewConexionInversa.Clear();
            bloquesPreviewConexion.Clear();
            bloquesPreviewConexionInversa.Clear();
            puntosPreviewInversionMarcha.Clear();
            if (lineaEnEdicion == null || lineaEnEdicion.cerrada)
                estadoConexionTexto = "Pulsa '+ Nueva Línea' o 'Despachar Tren'";
            else if (lineaEnEdicion.paradas.Count == 0)
                estadoConexionTexto = $"Editando {lineaEnEdicion.nombre}: clic en la 1ª estación";
            else
                estadoConexionTexto = "Pasa el cursor sobre la siguiente estación";
            return;
        }

        Estacion origen = lineaEnEdicion.paradas[lineaEnEdicion.paradas.Count - 1];
        Estacion destino = estacionHoverActual;
        if (origen == destino) { OcultarIndicadoresPreview(); return; }

        string motivo = "No se encontró el buscador de rutas ferroviarias.";
        conexionPreviewValida = false;
        if (buscadorRutas != null)
        {
            conexionPreviewValida = buscadorRutas.BuscarRuta(
                origen,
                destino,
                out puntosPreviewConexion,
                out bloquesPreviewConexion,
                out puntosPreviewConexionInversa,
                out bloquesPreviewConexionInversa,
                out puntosPreviewInversionMarcha,
                out motivo,
                CalcularLongitudConvoy(Mathf.Max(0, lineaEnEdicion.vagonesPorConvoy)));
        }

        indicadorConexionLR.enabled = true;
        if (conexionPreviewValida)
        {
            Color verde = new Color(0.1f, 0.95f, 0.3f, 0.9f);
            indicadorConexionLR.positionCount = puntosPreviewConexion.Count;
            indicadorConexionLR.SetPositions(puntosPreviewConexion.ToArray());
            indicadorConexionLR.startColor = verde;
            indicadorConexionLR.endColor = verde;

            if (puntosPreviewConexionInversa.Count >= 2)
            {
                indicadorConexionInversoLR.enabled = true;
                indicadorConexionInversoLR.positionCount = puntosPreviewConexionInversa.Count;
                indicadorConexionInversoLR.SetPositions(puntosPreviewConexionInversa.ToArray());
                indicadorConexionInversoLR.startColor = verde;
                indicadorConexionInversoLR.endColor = verde;
                estadoConexionTexto = $"VÁLIDA (VÍA DOBLE): {origen.nombreEstacion} <=> {destino.nombreEstacion}";
            }
            else
            {
                indicadorConexionInversoLR.enabled = false;
                estadoConexionTexto = $"VÁLIDA (1 VÍA): {origen.nombreEstacion} >>> {destino.nombreEstacion}";
            }
        }
        else
        {
            indicadorConexionInversoLR.enabled = false;
            puntosPreviewConexion = new List<Vector3> { origen.PuntoVia + Vector3.up * 0.2f, destino.PuntoVia + Vector3.up * 0.2f };
            indicadorConexionLR.positionCount = 2;
            indicadorConexionLR.SetPositions(puntosPreviewConexion.ToArray());
            indicadorConexionLR.startColor = new Color(0.95f, 0.15f, 0.15f, 0.9f);
            indicadorConexionLR.endColor = new Color(0.95f, 0.15f, 0.15f, 0.9f);
            estadoConexionTexto = $"BLOQUEADO: {motivo}";
        }
    }

    private void AgregarParadaALinea(Estacion destino)
    {
        var paradas = lineaEnEdicion.paradas;
        if (paradas.Count == 0)
        {
            paradas.Add(destino);
            destino.SetSeleccionada(true);
            return;
        }

        if (paradas[paradas.Count - 1] == destino) return;

        if (!conexionPreviewValida)
        {
            Debug.LogWarning($"No se puede conectar: {estadoConexionTexto}");
            return;
        }

        if (lineaEnEdicion.puntosRutaFisica.Count > 0 &&
            puntosPreviewConexion.Count > 0 &&
            DistanciaHorizontal(
                lineaEnEdicion.puntosRutaFisica[lineaEnEdicion.puntosRutaFisica.Count - 1],
                puntosPreviewConexion[0]) > 0.5f)
        {
            avisoLinea = "BLOQUEADO: El tramo siguiente no parte del mismo carril. Usa un Cruce X o finaliza la línea punto a punto.";
            Debug.LogWarning(avisoLinea);
            return;
        }

        bool esRetornoDosEstaciones = paradas.Count == 2 && destino == paradas[0];
        bool esMismoRecorridoEnSentidoInverso = esRetornoDosEstaciones &&
            lineaEnEdicion.bloquesRutaIds.Count > 0 &&
            lineaEnEdicion.bloquesRutaIds.Count == bloquesPreviewConexion.Count;
        if (esMismoRecorridoEnSentidoInverso)
        {
            for (int i = 0; i < lineaEnEdicion.bloquesRutaIds.Count; i++)
            {
                if (lineaEnEdicion.bloquesRutaIds[i] ==
                    bloquesPreviewConexion[bloquesPreviewConexion.Count - 1 - i])
                    continue;

                esMismoRecorridoEnSentidoInverso = false;
                break;
            }
        }

        if (esMismoRecorridoEnSentidoInverso)
        {
            lineaEnEdicion.tipo = TipoLinea.PuntoAPunto;
            CompletarLineaPuntoAPunto();
            return;
        }

        avisoLinea = "";
        float desplazamientoRuta = CalcularLongitudRuta(lineaEnEdicion.puntosRutaFisica);
        lineaEnEdicion.puntosRutaFisica.AddRange(puntosPreviewConexion);
        AgregarBloquesSinDuplicadosConsecutivos(
            lineaEnEdicion.bloquesRutaIds,
            bloquesPreviewConexion,
            false,
            true);
        for (int i = 0; i < puntosPreviewInversionMarcha.Count; i++)
            lineaEnEdicion.puntosInversionMarcha.Add(
                desplazamientoRuta + puntosPreviewInversionMarcha[i]);
        lineaEnEdicion.puntosInversionMarcha.Sort();

        bool teniaRutaPrevia = lineaEnEdicion.puntosRutaFisica.Count > puntosPreviewConexion.Count;
        if (puntosPreviewConexionInversa.Count >= 2 &&
            (!teniaRutaPrevia || lineaEnEdicion.esViaDoble))
        {
            lineaEnEdicion.esViaDoble = true;
            lineaEnEdicion.puntosRutaFisicaInversa.InsertRange(0, puntosPreviewConexionInversa);
            AgregarBloquesSinDuplicadosConsecutivos(
                lineaEnEdicion.bloquesRutaIdsInversa,
                bloquesPreviewConexionInversa,
                true,
                true);
        }
        else
        {
            lineaEnEdicion.esViaDoble = false;
            lineaEnEdicion.puntosRutaFisicaInversa.Clear();
            lineaEnEdicion.bloquesRutaIdsInversa.Clear();
        }

        bool rutaFisicamenteCerrada = lineaEnEdicion.puntosRutaFisica.Count > 2 &&
            DistanciaHorizontal(
                lineaEnEdicion.puntosRutaFisica[0],
                lineaEnEdicion.puntosRutaFisica[lineaEnEdicion.puntosRutaFisica.Count - 1]) <= 0.5f;
        if (paradas.Count >= 2 && destino == paradas[0] && rutaFisicamenteCerrada)
        {
            if (lineaEnEdicion.puntosRutaFisica.Count > 2)
                lineaEnEdicion.puntosRutaFisica.Add(lineaEnEdicion.puntosRutaFisica[0]);

            if (lineaEnEdicion.esViaDoble && lineaEnEdicion.puntosRutaFisicaInversa.Count > 2)
                lineaEnEdicion.puntosRutaFisicaInversa.Add(lineaEnEdicion.puntosRutaFisicaInversa[0]);

            lineaEnEdicion.tipo = TipoLinea.Circular;
            lineaEnEdicion.cerrada = true;
            CrearVisualPermanenteLinea(lineaEnEdicion);
            LimpiarSeleccionVisualEstaciones();
            OcultarIndicadoresPreview();
            Debug.Log($"¡{lineaEnEdicion.nombre} validada como CIRCULAR!");
            lineaEnEdicion = null;
            return;
        }

        paradas.Add(destino);
        destino.SetSeleccionada(true);
    }

    public void FinalizarComoPuntoAPunto()
    {
        if (lineaEnEdicion == null || lineaEnEdicion.cerrada)
        {
            avisoLinea = "BLOQUEADO: no hay una línea en edición. Pulsa + Nueva línea.";
            return;
        }
        if (lineaEnEdicion.paradas.Count < 2)
        {
            avisoLinea = "BLOQUEADO: marca al menos 2 estaciones conectadas por rieles antes de terminar.";
            return;
        }

        if (!AsegurarRutaBloques(lineaEnEdicion))
        {
            avisoLinea = "BLOQUEADO: la línea no tiene una ruta válida con cantones.";
            Debug.LogWarning(avisoLinea);
            return;
        }

        lineaEnEdicion.esViaDoble =
            lineaEnEdicion.puntosRutaFisicaInversa.Count >= 2 &&
            lineaEnEdicion.bloquesRutaIdsInversa.Count > 0;
        if (!lineaEnEdicion.esViaDoble)
        {
            lineaEnEdicion.puntosRutaFisicaInversa.Clear();
            lineaEnEdicion.bloquesRutaIdsInversa.Clear();
        }

        CompletarLineaPuntoAPunto();
    }

    private void CompletarLineaPuntoAPunto()
    {
        avisoLinea = "";
        lineaEnEdicion.tipo = TipoLinea.PuntoAPunto;
        lineaEnEdicion.cerrada = true;
        CrearVisualPermanenteLinea(lineaEnEdicion);
        LimpiarSeleccionVisualEstaciones();
        OcultarIndicadoresPreview();

        Debug.Log(lineaEnEdicion.esViaDoble
            ? $"¡{lineaEnEdicion.nombre} validada como servicio de vía doble!"
            : $"¡{lineaEnEdicion.nombre} validada como servicio de vía simple!");
        lineaEnEdicion = null;
    }

    private float DistanciaHorizontal(Vector3 a, Vector3 b)
    {
        float dx = b.x - a.x;
        float dz = b.z - a.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    public void DespacharTrenEnLinea(LineaFerroviaria linea)
    {
        if (linea == null || !linea.cerrada || !AsegurarRutaBloques(linea))
            return;
        if (!ConfiguracionFrenadoValida())
            return;

        if (presupuesto < costoTren)
        {
            Debug.LogWarning($"Presupuesto insuficiente para despachar un convoy (${costoTren:N0}).");
            return;
        }

        Estacion andenInicial = ObtenerAndenInicialCompartido(linea);
        if (andenInicial != null)
        {
            if (despachosPendientes.ContainsKey(andenInicial))
            {
                Debug.LogWarning($"Ya hay un despacho pendiente para el andén de {andenInicial.nombreEstacion}.");
                return;
            }

            if (EstaAndenOcupado(andenInicial))
            {
                despachosPendientes.Add(andenInicial, new DespachoPendiente
                {
                    linea = linea,
                    tiempoRestante = EsperaDespachoAndenSimple
                });
                Debug.Log($"El andén de {andenInicial.nombreEstacion} está ocupado. Despacho en {EsperaDespachoAndenSimple:F0} segundos.");
                return;
            }
        }

        CrearTrenEnLinea(linea);
    }

    private bool CrearTrenEnLinea(LineaFerroviaria linea)
    {
        if (linea == null || !linea.cerrada || !AsegurarRutaBloques(linea))
            return false;
        if (!ConfiguracionFrenadoValida())
            return false;
        if (presupuesto < costoTren)
        {
            Debug.LogWarning($"Presupuesto insuficiente para despachar un convoy (${costoTren:N0}).");
            return false;
        }

        bool usarRutaInversa = linea.tipo == TipoLinea.Circular &&
            linea.esViaDoble && linea.trenesActivos % 2 == 1;
        List<Vector3> puntosRuta = usarRutaInversa
            ? linea.puntosRutaFisicaInversa
            : linea.puntosRutaFisica;
        List<string> bloquesRutaIds = usarRutaInversa
            ? linea.bloquesRutaIdsInversa
            : linea.bloquesRutaIds;
        float largoConvoy = CalcularLongitudConvoy(Mathf.Max(0, linea.vagonesPorConvoy));
        if (puntosRuta.Count < 2 || bloquesRutaIds.Count == 0 ||
            CalcularLongitudRuta(puntosRuta) <= largoConvoy)
        {
            Debug.LogError($"La ruta de {linea.nombre} no tiene longitud o cantones suficientes para el convoy.");
            return false;
        }

        GameObject objetoConvoy = new GameObject($"Convoy_{linea.nombre}_{linea.trenesActivos + 1}");
        ControladorTren controlador = objetoConvoy.AddComponent<ControladorTren>();
        VistaConvoy vista = objetoConvoy.AddComponent<VistaConvoy>();
        ConfigurarModulosConvoy(vista, Mathf.Max(0, linea.vagonesPorConvoy), linea.colorLinea, largoConvoy);
        controlador.ConfigurarDesaceleracion(CalcularDesaceleracionConvoy(linea.vagonesPorConvoy));
        List<float> puntosInversionMarcha = usarRutaInversa
            ? ObtenerPuntosInversionInversa(linea)
            : linea.puntosInversionMarcha;
        controlador.Inicializar(
            Guid.NewGuid().ToString("N"),
            puntosRuta,
            bloquesRutaIds,
            largoConvoy,
            velocidadMaximaLocoMs,
            velocidadMaximaCargaMs,
            requiereCatenaria,
            prioridadServicio,
            puntosInversionMarcha);
        controlador.AsignarLinea(linea, usarRutaInversa);
        if (!trenesPorLinea.TryGetValue(linea, out List<ControladorTren> trenesLinea))
        {
            trenesLinea = new List<ControladorTren>();
            trenesPorLinea.Add(linea, trenesLinea);
        }
        trenesLinea.Add(controlador);

        List<Vector3> puntosParada = new List<Vector3>();
        if (linea.paradas != null)
        {
            for (int i = 0; i < linea.paradas.Count; i++)
            {
                if (linea.paradas[i] != null)
                    puntosParada.Add(linea.paradas[i].PuntoVia);
            }
        }
        controlador.ConfigurarParadas(puntosParada);

        presupuesto -= costoTren;
        linea.trenesActivos++;
        Debug.Log($"Convoy #{linea.trenesActivos} despachado en {linea.nombre}.");
        return true;
    }

    private void ConfigurarModulosConvoy(
        VistaConvoy vista,
        int cantidadVagones,
        Color color,
        float longitudTotal)
    {
        List<ModuloConvoyDespacho> modulos = new List<ModuloConvoyDespacho>();
        int unidades = Mathf.Clamp(unidadesPorTren, 1, 3);
        int vagones = Mathf.Clamp(cantidadVagones, 0, MaxVagonesPorLinea);
        for (int unidad = 0; unidad < unidades; unidad++)
        {
            modulos.Add(CrearModuloConvoy(vista.transform, prefabLocomotora,
                $"U{unidad + 1}_Cabina_A", largoLocomotora, color));
            for (int i = 0; i < vagones; i++)
            {
                modulos.Add(CrearModuloConvoy(vista.transform, prefabVagonPasajeros,
                    $"U{unidad + 1}_Coche_{i + 1}", largoVagon, color));
            }

            ModuloConvoyDespacho cabinaTrasera = CrearModuloConvoy(
                vista.transform,
                prefabLocomotora,
                $"U{unidad + 1}_Cabina_B",
                largoLocomotora,
                color);
            cabinaTrasera.FinUnidad = true;
            modulos.Add(cabinaTrasera);
        }

        float longitudCalculada = 0f;
        for (int i = 0; i < modulos.Count; i++)
        {
            ModuloConvoyDespacho modulo = modulos[i];
            if (i < modulos.Count - 1)
            {
                modulo.SeparacionDespues = modulo.FinUnidad
                    ? ConfiguracionEscala.SeparacionEntreUnidades
                    : ConfiguracionEscala.SeparacionAcopleModulos;
                longitudCalculada += modulo.SeparacionDespues;
            }
            longitudCalculada += modulo.LongitudMetros;
        }

        float distanciaDesdeFrente = 0f;
        for (int i = 0; i < modulos.Count; i++)
        {
            ModuloConvoyDespacho modulo = modulos[i];
            float desplazamiento = longitudTotal * 0.5f -
                (distanciaDesdeFrente + modulo.LongitudMetros * 0.5f);
            vista.Modulos.Add(new VistaConvoy.ModuloVisual
            {
                modulo = modulo.Transform,
                desplazamientoCentroMetros = desplazamiento,
                longitudMetros = modulo.LongitudMetros,
                centroLocalZ = 0f
            });
            vista.ModulosInvertidos.Add(i == modulos.Count - 1);

            if (i < modulos.Count - 1)
            {
                Transform conector = CrearConectorConvoy(
                    vista.transform,
                    $"Conector_{i + 1}",
                    vista.EscalaFallbackConector);
                vista.Conectores.Add(conector);
            }

            distanciaDesdeFrente += modulo.LongitudMetros + modulo.SeparacionDespues;
        }

        Camera camaraDelantera = CrearCamaraTecho(
            modulos[0].Transform,
            "Camara_Techo_Delantera",
            false);
        Camera camaraTrasera = CrearCamaraTecho(
            modulos[modulos.Count - 1].Transform,
            "Camara_Techo_Trasera",
            true);
        vista.ConfigurarCamaras(camaraDelantera, camaraTrasera);

        if (!Mathf.Approximately(longitudCalculada, longitudTotal))
            Debug.LogWarning("La longitud visual del convoy difiere de la longitud usada por el controlador.", this);
    }

    private static Camera CrearCamaraTecho(Transform padre, string nombre, bool mirarHaciaAtras)
    {
        GameObject objetoCamara = new GameObject(nombre);
        objetoCamara.transform.SetParent(padre, false);
        objetoCamara.transform.localPosition = new Vector3(0f, 4.2f, mirarHaciaAtras ? -1.5f : 1.5f);
        objetoCamara.transform.localRotation = Quaternion.Euler(5f, mirarHaciaAtras ? 180f : 0f, 0f);
        Camera camara = objetoCamara.AddComponent<Camera>();
        camara.fieldOfView = 70f;
        camara.nearClipPlane = 0.1f;
        camara.enabled = false;
        return camara;
    }

    private ModuloConvoyDespacho CrearModuloConvoy(
        Transform padre,
        GameObject prefab,
        string nombre,
        float longitud,
        Color color)
    {
        Transform modulo = CrearVisualModulo(
            padre,
            prefab,
            nombre,
            new Vector3(
                ConfiguracionEscala.AnchoModuloTren,
                ConfiguracionEscala.AltoModuloTren,
                longitud),
            color);
        return new ModuloConvoyDespacho
        {
            Transform = modulo,
            LongitudMetros = Mathf.Max(0.01f, longitud)
        };
    }

    private Transform CrearConectorConvoy(
        Transform padre,
        string nombre,
        Vector3 escalaFallback)
    {
        GameObject raiz = new GameObject(nombre);
        raiz.transform.SetParent(padre, false);
        if (prefabConector != null)
        {
            GameObject modelo = Instantiate(prefabConector, raiz.transform, false);
            modelo.name = "Modelo";
        }
        else
        {
            GameObject modelo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            modelo.name = "Modelo";
            modelo.transform.SetParent(raiz.transform, false);
            modelo.transform.localScale = escalaFallback;
            Destroy(modelo.GetComponent<Collider>());
            AplicarColorModulo(modelo, new Color(0.18f, 0.18f, 0.18f));
        }

        return raiz.transform;
    }

    private Transform CrearVisualModulo(
        Transform padre,
        GameObject prefab,
        string nombre,
        Vector3 escalaRespaldo,
        Color color)
    {
        GameObject modulo;
        if (prefab != null)
        {
            modulo = Instantiate(prefab, padre, false);
        }
        else
        {
            modulo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            modulo.transform.SetParent(padre, false);
            modulo.transform.localScale = escalaRespaldo;
            Destroy(modulo.GetComponent<Collider>());
            AplicarColorModulo(modulo, color);
        }

        modulo.name = nombre;
        modulo.transform.localPosition = Vector3.zero;
        modulo.transform.localRotation = Quaternion.identity;
        return modulo.transform;
    }

    private static void AplicarColorModulo(GameObject modulo, Color color)
    {
        foreach (Renderer renderer in modulo.GetComponentsInChildren<Renderer>(true))
        {
            renderer.material.color = color;
            if (renderer.material.HasProperty("_BaseColor"))
                renderer.material.SetColor("_BaseColor", color);
        }
    }

    private float CalcularLongitudConvoy(int cantidadVagones)
    {
        int unidades = Mathf.Clamp(unidadesPorTren, 1, 3);
        int vagones = Mathf.Clamp(cantidadVagones, 0, MaxVagonesPorLinea);
        float longitudUnidad = 2f * Mathf.Max(0.01f, largoLocomotora) +
            vagones * Mathf.Max(0.01f, largoVagon) +
            (vagones + 1) * ConfiguracionEscala.SeparacionAcopleModulos;
        return unidades * longitudUnidad +
            (unidades - 1) * ConfiguracionEscala.SeparacionEntreUnidades;
    }

    private static float CalcularLongitudRuta(List<Vector3> puntos)
    {
        float longitud = 0f;
        for (int i = 1; i < puntos.Count; i++)
            longitud += Vector3.Distance(puntos[i - 1], puntos[i]);
        return longitud;
    }

    private void ActualizarDespachosPendientes(float deltaTime)
    {
        if (despachosPendientes.Count == 0)
            return;

        List<Estacion> estaciones = new List<Estacion>(despachosPendientes.Keys);
        foreach (Estacion estacion in estaciones)
        {
            if (estacion == null)
            {
                despachosPendientes.Remove(estacion);
                continue;
            }

            DespachoPendiente pendiente = despachosPendientes[estacion];
            pendiente.tiempoRestante = Mathf.Max(0f, pendiente.tiempoRestante - deltaTime);
            if (pendiente.tiempoRestante > 0f || EstaAndenOcupado(estacion))
                continue;

            LineaFerroviaria linea = pendiente.linea;
            if (linea == null || !linea.cerrada || !AsegurarRutaBloques(linea))
            {
                despachosPendientes.Remove(estacion);
                Debug.LogWarning($"Se canceló el despacho pendiente: la línea de {estacion.nombreEstacion} ya no es válida.");
                continue;
            }

            if (!ConfiguracionFrenadoValida())
            {
                despachosPendientes.Remove(estacion);
                continue;
            }

            if (presupuesto < costoTren)
            {
                despachosPendientes.Remove(estacion);
                Debug.LogWarning($"Se canceló el despacho pendiente de {linea.nombre}: presupuesto insuficiente.");
                continue;
            }

            if (CrearTrenEnLinea(linea))
                despachosPendientes.Remove(estacion);
        }
    }

    private static Estacion ObtenerAndenInicialCompartido(LineaFerroviaria linea)
    {
        if (linea == null || linea.paradas == null ||
            linea.paradas.Count == 0 || linea.paradas[0] == null)
            return null;

        return linea.paradas[0];
    }

    private bool EstaAndenOcupado(Estacion estacion)
    {
        if (estacion == null || estacion.tramoAsociado == null)
            return false;

        CentroControlTrafico centroControl = CentroControlTrafico.Instancia;
        if (centroControl == null)
            return false;

        foreach (ControladorTren tren in centroControl.TrenesRegistrados)
        {
            if (tren == null ||
                !estacion.tramoAsociado.ObtenerPuntoMasCercano(
                    tren.EvaluarPuntoEnRuta(tren.PosicionCentroMetros), 8f, out _, out _))
                continue;

            float radioOcupacion = ConfiguracionEscala.LargoEstacion * 0.5f +
                tren.LongitudConvoyMetros * 0.5f + 2f;
            if (DistanciaHorizontal(
                    estacion.PuntoVia,
                    tren.EvaluarPuntoEnRuta(tren.PosicionCentroMetros)) <= radioOcupacion)
                return true;
        }

        return false;
    }

    public bool TieneDespachoPendiente(LineaFerroviaria linea)
    {
        Estacion estacion = ObtenerAndenInicialCompartido(linea);
        return estacion != null && despachosPendientes.ContainsKey(estacion);
    }

    public string TextoBotonDespacho(LineaFerroviaria linea)
    {
        Estacion estacion = ObtenerAndenInicialCompartido(linea);
        if (estacion == null || !despachosPendientes.TryGetValue(estacion, out DespachoPendiente pendiente))
            return "Despachar";

        return pendiente.tiempoRestante > 0f
            ? $"En {Mathf.CeilToInt(pendiente.tiempoRestante)} s"
            : "Andén ocupado";
    }

    private bool ConfiguracionFrenadoValida()
    {
        if (EsFinito(masaLocomotoraKg) && masaLocomotoraKg > 0f &&
            EsFinito(fuerzaFrenadoLocomotoraN) && fuerzaFrenadoLocomotoraN > 0f &&
            EsFinito(masaVagonKg) && masaVagonKg > 0f &&
            EsFinito(fuerzaFrenadoVagonN) && fuerzaFrenadoVagonN > 0f)
            return true;

        Debug.LogError(
            "La masa y la fuerza de frenado de locomotoras y vagones deben ser mayores que cero.",
            this);
        return false;
    }

    private float CalcularDesaceleracionConvoy(int cantidadVagones)
    {
        int unidades = Mathf.Clamp(unidadesPorTren, 1, 3);
        int vagones = Mathf.Clamp(cantidadVagones, 0, MaxVagonesPorLinea);
        float masaTotal = unidades * (2f * masaLocomotoraKg + vagones * masaVagonKg);
        float fuerzaFrenadoTotal = unidades *
            (2f * fuerzaFrenadoLocomotoraN + vagones * fuerzaFrenadoVagonN);
        return fuerzaFrenadoTotal / masaTotal;
    }

    private static bool EsFinito(float valor)
    {
        return !float.IsNaN(valor) && !float.IsInfinity(valor);
    }

    private void CrearVisualPermanenteLinea(LineaFerroviaria linea)
    {
        EliminarVisualPermanenteLinea(linea);
        List<GameObject> visuales = new List<GameObject>();

        if (linea.puntosRutaFisica.Count >= 2)
        {
            GameObject objVis = new GameObject($"Visual_{linea.nombre}_Principal");
            objVis.transform.SetParent(transform);
            LineRenderer lr = objVis.AddComponent<LineRenderer>();
            ConfigurarVisualLinea(lr, linea.colorLinea, linea.puntosRutaFisica);
            visuales.Add(objVis);
        }

        if (linea.puntosRutaFisicaInversa != null && linea.puntosRutaFisicaInversa.Count >= 2)
        {
            GameObject objVisInv = new GameObject($"Visual_{linea.nombre}_Paralelo");
            objVisInv.transform.SetParent(transform);
            LineRenderer lrInv = objVisInv.AddComponent<LineRenderer>();
            ConfigurarVisualLinea(lrInv, linea.colorLinea, linea.puntosRutaFisicaInversa);
            visuales.Add(objVisInv);
        }

        visualesPorLinea[linea] = visuales;
    }

    private void EliminarVisualPermanenteLinea(LineaFerroviaria linea)
    {
        if (linea == null || !visualesPorLinea.TryGetValue(linea, out List<GameObject> visuales))
            return;

        for (int i = 0; i < visuales.Count; i++)
        {
            if (visuales[i] != null)
                Destroy(visuales[i]);
        }

        visualesPorLinea.Remove(linea);
    }

    private void ConfigurarVisualLinea(LineRenderer lr, Color col, List<Vector3> pts)
    {
        lr.startWidth = 0.28f;
        lr.endWidth = 0.28f;
        lr.sharedMaterial = TramoVia.MaterialLineaCompartido;
        lr.startColor = col;
        lr.endColor = col;
        lr.positionCount = pts.Count;

        for (int i = 0; i < pts.Count; i++)
            lr.SetPosition(i, pts[i] + Vector3.up * 0.03f);
    }

    private bool AsegurarRutaBloques(LineaFerroviaria linea)
    {
        if (linea == null)
            return false;
        if (linea.puntosRutaFisica != null && linea.puntosRutaFisica.Count >= 2 &&
            ContieneBloquesRegistrados(linea.bloquesRutaIds) &&
            !RequiereReconstruirRutaPorCambioSentido(linea))
        {
            if (linea.esViaDoble &&
                (!ContieneBloquesRegistrados(linea.bloquesRutaIdsInversa) ||
                 linea.puntosRutaFisicaInversa == null ||
                 linea.puntosRutaFisicaInversa.Count < 2))
            {
                linea.esViaDoble = false;
                linea.puntosRutaFisicaInversa = new List<Vector3>();
                linea.bloquesRutaIdsInversa = new List<string>();
            }
            return true;
        }
        if (linea.paradas == null || linea.paradas.Count < 2 || buscadorRutas == null)
            return false;

        List<Vector3> puntosRuta = new List<Vector3>();
        List<Vector3> puntosRutaInversa = new List<Vector3>();
        List<string> bloquesRutaIds = new List<string>();
        List<string> bloquesRutaIdsInversa = new List<string>();
        List<float> puntosInversionMarcha = new List<float>();
        bool rutaDoble = true;
        int cantidadTramos = linea.paradas.Count - 1;
        if (linea.tipo == TipoLinea.Circular &&
            linea.paradas[linea.paradas.Count - 1] != linea.paradas[0])
            cantidadTramos++;

        for (int i = 0; i < cantidadTramos; i++)
        {
            Estacion origen = linea.paradas[i % linea.paradas.Count];
            Estacion destino = linea.paradas[(i + 1) % linea.paradas.Count];
            if (origen == null || destino == null)
                return false;

            if (!buscadorRutas.BuscarRuta(
                    origen,
                    destino,
                    out List<Vector3> puntosTramo,
                    out List<string> bloquesTramo,
                    out List<Vector3> puntosTramoInverso,
                    out List<string> bloquesTramoInverso,
                    out List<float> inversionesTramo,
                    out string motivo,
                    CalcularLongitudConvoy(Mathf.Max(0, linea.vagonesPorConvoy))))
            {
                Debug.LogWarning($"No se pudo reconstruir la ruta de {linea.nombre}: {motivo}", this);
                return false;
            }

            float desplazamientoRuta = CalcularLongitudRuta(puntosRuta);
            puntosRuta.AddRange(puntosTramo);
            for (int j = 0; j < inversionesTramo.Count; j++)
                puntosInversionMarcha.Add(desplazamientoRuta + inversionesTramo[j]);
            AgregarBloquesSinDuplicadosConsecutivos(
                bloquesRutaIds,
                bloquesTramo,
                false,
                true);
            if (rutaDoble && puntosTramoInverso.Count >= 2 && bloquesTramoInverso.Count > 0)
            {
                puntosRutaInversa.InsertRange(0, puntosTramoInverso);
                AgregarBloquesSinDuplicadosConsecutivos(
                    bloquesRutaIdsInversa,
                    bloquesTramoInverso,
                    true,
                    true);
            }
            else
            {
                rutaDoble = false;
            }
        }

        if (puntosRuta.Count < 2 || bloquesRutaIds.Count == 0)
            return false;

        linea.puntosRutaFisica = puntosRuta;
        linea.bloquesRutaIds = bloquesRutaIds;
        linea.esViaDoble = rutaDoble;
        linea.puntosRutaFisicaInversa = rutaDoble ? puntosRutaInversa : new List<Vector3>();
        linea.bloquesRutaIdsInversa = rutaDoble ? bloquesRutaIdsInversa : new List<string>();
        linea.puntosInversionMarcha = puntosInversionMarcha;
        return true;
    }

    private static bool RequiereReconstruirRutaPorCambioSentido(LineaFerroviaria linea)
    {
        if (linea.puntosInversionMarcha != null && linea.puntosInversionMarcha.Count > 0)
            return false;

        List<Vector3> puntos = linea.puntosRutaFisica;
        for (int i = 1; i < puntos.Count - 1; i++)
        {
            Vector3 direccionAnterior = puntos[i] - puntos[i - 1];
            Vector3 direccionSiguiente = puntos[i + 1] - puntos[i];
            if (direccionAnterior.sqrMagnitude <= 0.000001f ||
                direccionSiguiente.sqrMagnitude <= 0.000001f)
                continue;

            if (Vector3.Dot(direccionAnterior.normalized, direccionSiguiente.normalized) < -0.2f)
                return true;
        }

        return false;
    }

    private bool ContieneBloquesRegistrados(List<string> ids)
    {
        if (gestorRedBloques == null || ids == null || ids.Count == 0)
            return false;

        for (int i = 0; i < ids.Count; i++)
        {
            if (gestorRedBloques.ObtenerBloque(ids[i]) == null)
                return false;
        }

        return true;
    }

    private static void AgregarBloquesSinDuplicadosConsecutivos(
        List<string> destino,
        List<string> nuevos,
        bool insertarAlInicio,
        bool preservarRepeticionesInternas = false)
    {
        if (destino == null || nuevos == null || nuevos.Count == 0)
            return;

        int cantidadDestinoAnterior = destino.Count;
        List<string> combinados = new List<string>(nuevos.Count + destino.Count);
        if (insertarAlInicio)
        {
            combinados.AddRange(nuevos);
            combinados.AddRange(destino);
        }
        else
        {
            combinados.AddRange(destino);
            combinados.AddRange(nuevos);
        }

        destino.Clear();
        int indiceUnion = insertarAlInicio ? nuevos.Count : cantidadDestinoAnterior;
        for (int i = 0; i < combinados.Count; i++)
        {
            bool repeticion = destino.Count > 0 &&
                string.Equals(destino[destino.Count - 1], combinados[i], StringComparison.Ordinal);
            if (!repeticion ||
                (preservarRepeticionesInternas && i != indiceUnion))
                destino.Add(combinados[i]);
        }
    }

    private static List<float> ObtenerPuntosInversionInversa(LineaFerroviaria linea)
    {
        List<float> resultado = new List<float>();
        if (linea == null || linea.puntosInversionMarcha == null)
            return resultado;

        float longitud = CalcularLongitudRuta(linea.puntosRutaFisica);
        for (int i = 0; i < linea.puntosInversionMarcha.Count; i++)
            resultado.Add(longitud - linea.puntosInversionMarcha[i]);
        resultado.Sort();
        return resultado;
    }

    private void ActualizarHoverEstaciones(Vector3 puntoSuelo)
    {
        Estacion nuevaHover = null;
        float minDist = ConfiguracionEscala.LargoEstacion * 0.5f + 2.0f;
        if (constructorEstaciones == null || constructorEstaciones.todasLasEstaciones == null)
            return;

        foreach (Estacion est in constructorEstaciones.todasLasEstaciones)
        {
            if (est == null)
                continue;

            float d = Vector3.Distance(new Vector3(puntoSuelo.x, 0, puntoSuelo.z), new Vector3(est.transform.position.x, 0, est.transform.position.z));
            if (d < minDist) { minDist = d; nuevaHover = est; }
        }

        if (nuevaHover != estacionHoverActual)
        {
            if (estacionHoverActual != null) estacionHoverActual.SetHover(false);
            estacionHoverActual = nuevaHover;
            if (estacionHoverActual != null) estacionHoverActual.SetHover(true);
        }
    }

    public float Presupuesto => presupuesto;
    public ModoHerramienta ModoActual => modoActual;
    public IReadOnlyList<LineaFerroviaria> Lineas => lineas;
    public ConstructorVias Vias => constructorVias;
    public float CostoEstacion => constructorEstaciones != null ? constructorEstaciones.costoEstacion : 0f;
    public float CostoCruceX => constructorCruces != null ? constructorCruces.CostoCruceX : 0f;
    public float CostoDesvio => constructorDesvios != null ? constructorDesvios.CostoDesvio : 0f;

    /// <summary>Texto de estado de la herramienta activa (sin atajos de teclado).</summary>
    public string TextoEstadoModo()
    {
        switch (modoActual)
        {
            case ModoHerramienta.ConstruirVias:
                return constructorVias != null ? constructorVias.ObtenerEstadoTexto() : "";
            case ModoHerramienta.ConstruirEstaciones:
                return "Acerca el cursor a una vía para encajar la estación";
            case ModoHerramienta.ConstruirCruces:
                return constructorCruces != null ? constructorCruces.ObtenerEstadoTexto() : "";
            case ModoHerramienta.ConstruirDesvios:
                return constructorDesvios != null ? constructorDesvios.ObtenerEstadoTexto() : "";
            case ModoHerramienta.TrazarLinea:
                return string.IsNullOrEmpty(avisoLinea) ? estadoConexionTexto : avisoLinea;
            default:
                return "";
        }
    }

    public void CambiarVagones(int indice, int delta)
    {
        if (indice < 0 || indice >= lineas.Count) return;
        LineaFerroviaria lin = lineas[indice];
        if (lin.cerrada) return;
        lin.vagonesPorConvoy = Mathf.Clamp(lin.vagonesPorConvoy + delta, 0, MaxVagonesPorLinea);
    }

    public void DespacharTren(int indice)
    {
        if (indice < 0 || indice >= lineas.Count) return;
        DespacharTrenEnLinea(lineas[indice]);
    }

}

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
    public List<Vector3> rutaCarril1 = new List<Vector3>();
    public List<Vector3> rutaCarril2 = new List<Vector3>();
    public bool cerrada = false;
    public LineRenderer visualPermanente;
    public LineRenderer visualPermanenteInverso;
    public int trenesActivos = 0;

    // Posiciones guardadas de los cruces en X cercanos a las terminales
    public bool tieneCruceOrigen;
    [FormerlySerializedAs("posicionCruceOrigen")]
    public Vector3 coordCruceOrigen;
    public CruceX cruceOrigen;
    public bool tieneCruceDestino;
    [FormerlySerializedAs("posicionCruceDestino")]
    public Vector3 coordCruceDestino;
    public CruceX cruceDestino;

    // Geometría y terminales de una línea Punto a Punto en Vía Doble (cruces en X antes de cada terminal)
    [System.NonSerialized] public CorredorViaDoble corredor;
}

[RequireComponent(typeof(ConstructorVias))]
[RequireComponent(typeof(ConstructorEstaciones))]
[RequireComponent(typeof(ConstructorCruces))]
[RequireComponent(typeof(ConstructorDesvios))]
public class GestorLineas : MonoBehaviour
{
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
    [Tooltip("1 = unidad simple, 2 = unidad doble (dos unidades acopladas)")]
    [Range(1, 3)]
    [SerializeField] private int unidadesPorTren = 1;
    // Obsoleto: los modelos 3D ya no se escalan, siempre se usa su largo real.
    [HideInInspector]
    [SerializeField] private bool ajustarModelosAlLargo = false;
    [Tooltip("Para validar los andenes al crear líneas: largo del tren más largo que vas a usar (unidades)")]
    [Range(1, 3)]
    [SerializeField] private int unidadesMaximasParaAndenes = 2;

    [Header("Líneas")]
    public List<LineaFerroviaria> lineas = new List<LineaFerroviaria>();
    private LineaFerroviaria lineaEnEdicion;
    private int indiceLineaInspeccionada = -1;

    private ConstructorVias constructorVias;
    private ConstructorEstaciones constructorEstaciones;
    private ConstructorCruces constructorCruces;
    private ConstructorDesvios constructorDesvios;
    private Camera cam;
    private CamaraCenital controladorCamara;
    private Estacion estacionHoverActual;

    private LineRenderer indicadorConexionLR;
    private LineRenderer indicadorConexionInversoLR;
    private List<Vector3> puntosPreviewConexion = new List<Vector3>();
    private List<Vector3> puntosPreviewConexionInversa = new List<Vector3>();
    private bool conexionPreviewValida = false;
    private string estadoConexionTexto = "";
    private string avisoLinea = "";   // último motivo por el que no se pudo terminar/crear una línea

    private const int MaxVagonesPorLinea = 99;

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
        AsegurarIndicadoresConexion();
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
            indicadorConexionLR.material = new Material(Shader.Find("Sprites/Default"));
            indicadorConexionLR.enabled = false;
        }

        if (indicadorConexionInversoLR == null)
        {
            GameObject objIndInv = new GameObject("IndicadorConexionLineaInverso");
            objIndInv.transform.SetParent(transform);
            indicadorConexionInversoLR = objIndInv.AddComponent<LineRenderer>();
            indicadorConexionInversoLR.startWidth = 0.35f;
            indicadorConexionInversoLR.endWidth = 0.35f;
            indicadorConexionInversoLR.material = new Material(Shader.Find("Sprites/Default"));
            indicadorConexionInversoLR.enabled = false;
        }
    }

    private bool CursorSobreHUD(Vector2 posMouseScreen)
    {
        // La interfaz ahora es un Canvas: si el cursor está sobre cualquier elemento UI, no se construye debajo.
        return UnityEngine.EventSystems.EventSystem.current != null &&
               UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject();
    }

    private Tren EncontrarTrenBajoCursor(Ray rayo)
    {
        Tren trenCercano = null;
        float distanciaCercana = float.PositiveInfinity;
        IReadOnlyList<Tren> trenes = Tren.TodosLosTrenes;

        for (int i = 0; i < trenes.Count; i++)
        {
            Tren tren = trenes[i];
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
        var mouse = Mouse.current;
        var keyboard = Keyboard.current;
        if (cam == null) cam = Camera.main;

        if (keyboard != null && keyboard.cKey.wasPressedThisFrame &&
            controladorCamara != null && controladorCamara.TrenSeguido != null)
        {
            CamaraTren camTren = controladorCamara.TrenSeguido.GetComponent<CamaraTren>();
            if (camTren != null && camTren.camaraCabina != null)
            {
                bool activarCabina = !camTren.camaraCabina.gameObject.activeSelf;
                camTren.ActivarVistaCabina(activarCabina);
                if (cam != null)
                    cam.gameObject.SetActive(!activarCabina);
            }
        }

        if (mouse == null || cam == null) return;

        AsegurarIndicadoresConexion();

        if (keyboard != null && keyboard.tabKey.wasPressedThisFrame)
            CambiarModo();

        if (keyboard != null && keyboard.vKey.wasPressedThisFrame && modoActual == ModoHerramienta.ConstruirVias)
            constructorVias.AlternarTipoVia();

        if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
        {
            constructorVias.CancelarConstruccion();
            constructorCruces.OcultarPreview();
            constructorDesvios.OcultarPreview();
            indiceLineaInspeccionada = -1;
        }

        Vector2 posMouse = mouse.position.ReadValue();
        bool sobreInterfaz = CursorSobreHUD(posMouse);

        Ray ray = cam.ScreenPointToRay(posMouse);
        bool clicEnTren = false;
        if (mouse.leftButton.wasPressedThisFrame && !sobreInterfaz && !constructorVias.EstaConstruyendo)
        {
            Tren tren = EncontrarTrenBajoCursor(ray);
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
        indiceLineaInspeccionada = -1;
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
        foreach (var est in FindObjectsByType<Estacion>(FindObjectsSortMode.None))
            est.SetSeleccionada(false);
    }

    private void ActualizarPreviewConexionLinea()
    {
        AsegurarIndicadoresConexion();

        if (lineaEnEdicion == null || lineaEnEdicion.cerrada || lineaEnEdicion.paradas.Count == 0 || estacionHoverActual == null)
        {
            OcultarIndicadoresPreview();
            puntosPreviewConexion.Clear();
            puntosPreviewConexionInversa.Clear();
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

        conexionPreviewValida = BuscarRutaSobreRieles(origen, destino, out puntosPreviewConexion, out puntosPreviewConexionInversa, out string motivo);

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

        avisoLinea = "";
        lineaEnEdicion.puntosRutaFisica.AddRange(puntosPreviewConexion);

        if (puntosPreviewConexionInversa.Count >= 2)
        {
            lineaEnEdicion.esViaDoble = true;
            lineaEnEdicion.puntosRutaFisicaInversa.InsertRange(0, puntosPreviewConexionInversa);
        }
        else
        {
            lineaEnEdicion.esViaDoble = false;
            lineaEnEdicion.puntosRutaFisicaInversa.Clear();
        }

        if (paradas.Count >= 3 && destino == paradas[0])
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
            indiceLineaInspeccionada = lineas.IndexOf(lineaEnEdicion);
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

        Estacion estInicio = lineaEnEdicion.paradas[0];
        Estacion estFin = lineaEnEdicion.paradas[lineaEnEdicion.paradas.Count - 1];

        bool esCorredorViaDoble = lineaEnEdicion.esViaDoble &&
                                  lineaEnEdicion.puntosRutaFisicaInversa.Count >= 2 &&
                                  estInicio.tramoAsociado != null && estFin.tramoAsociado != null &&
                                  estInicio.tramoAsociado.tipoVia == TipoVia.ViaDoble &&
                                  estFin.tramoAsociado.tipoVia == TipoVia.ViaDoble;

        if (esCorredorViaDoble)
        {
            // Vía de vuelta (de la terminal de fin a la de inicio). Si no se guardó, se busca sobre los rieles.
            List<Vector3> rutaVuelta = new List<Vector3>(lineaEnEdicion.puntosRutaFisicaInversa);
            if (rutaVuelta.Count < 2 &&
                !BuscarRutaSobreRieles(estFin, estInicio, out rutaVuelta, out _, out string motivoRetorno))
            {
                avisoLinea = $"BLOQUEADO: no hay vía de vuelta en vía doble ({motivoRetorno}).";
                Debug.LogWarning($"No se puede cerrar Punto a Punto en Vía Doble: {motivoRetorno}");
                return;
            }

            List<Estacion> intermedias = lineaEnEdicion.paradas.GetRange(1, lineaEnEdicion.paradas.Count - 2);
            float largoConvoy = LongitudConvoyEstimada(lineaEnEdicion);

            if (!CorredorViaDoble.Construir(
                    lineaEnEdicion.puntosRutaFisica,
                    rutaVuelta,
                    estInicio,
                    estFin,
                    intermedias,
                    ConstructorCruces.CrucesConstruidos,
                    largoConvoy,
                    out CorredorViaDoble corredor,
                    out string error))
            {
                avisoLinea = $"BLOQUEADO: {error}";
                Debug.LogWarning($"No se puede cerrar {lineaEnEdicion.nombre} en vía doble: {error}");
                return;
            }

            lineaEnEdicion.corredor = corredor;
            lineaEnEdicion.puntosRutaFisica = corredor.ConstruirCarrilVisual(true);
            lineaEnEdicion.puntosRutaFisicaInversa = corredor.ConstruirCarrilVisual(false);
            lineaEnEdicion.esViaDoble = true;
        }
        else
        {
            // En Vía Simple Punto a Punto: mantener solo el trazado de ida.
            // El tren invertirá su sentido de marcha (Push-Pull) en cada extremo sin atravesarse.
            lineaEnEdicion.puntosRutaFisicaInversa.Clear();
            lineaEnEdicion.esViaDoble = false;
        }

        CompletarLineaPuntoAPunto(esCorredorViaDoble);
    }

    private void CompletarLineaPuntoAPunto(bool esCorredorViaDoble)
    {
        avisoLinea = "";
        lineaEnEdicion.tipo = TipoLinea.PuntoAPunto;
        lineaEnEdicion.cerrada = true;
        CrearVisualPermanenteLinea(lineaEnEdicion);
        LimpiarSeleccionVisualEstaciones();
        OcultarIndicadoresPreview();

        indiceLineaInspeccionada = lineas.IndexOf(lineaEnEdicion);
        Debug.Log(esCorredorViaDoble
            ? $"¡{lineaEnEdicion.nombre} validada con cruces en X antes de ambas estaciones terminales!"
            : $"¡{lineaEnEdicion.nombre} validada como línea de una vía, sin cruces en X!");
        lineaEnEdicion = null;
    }

    private int IndicePuntoMasCercano(List<Vector3> puntos, Vector3 posicion)
    {
        int indice = 0;
        float distanciaMinima = float.MaxValue;
        for (int i = 0; i < puntos.Count; i++)
        {
            float distancia = DistanciaHorizontal(puntos[i], posicion);
            if (distancia < distanciaMinima)
            {
                distanciaMinima = distancia;
                indice = i;
            }
        }
        return indice;
    }

    private float DistanciaHorizontal(Vector3 a, Vector3 b)
    {
        float dx = b.x - a.x;
        float dz = b.z - a.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    private float LongitudHorizontalRuta(List<Vector3> puntos)
    {
        float longitud = 0f;
        for (int i = 1; i < puntos.Count; i++)
            longitud += DistanciaHorizontal(puntos[i - 1], puntos[i]);
        return longitud;
    }

   public void DespacharTrenEnLinea(LineaFerroviaria linea)
    {
        if (linea == null || !linea.cerrada || linea.puntosRutaFisica.Count < 2) return;

        if (presupuesto < costoTren)
        {
            Debug.LogWarning($"Presupuesto insuficiente para comprar tren (${costoTren:N0}).");
            return;
        }

        if (linea.corredor != null)
        {
            DespacharTrenEnCorredor(linea);
            return;
        }

        presupuesto -= costoTren;

        bool usarCarrilInverso = (linea.tipo == TipoLinea.Circular && linea.esViaDoble && (linea.trenesActivos % 2 == 1));
        bool esperarTurnoInicial = (linea.trenesActivos > 0 && !usarCarrilInverso);
        linea.trenesActivos++;

        GameObject objTren = new GameObject();
        objTren.name = $"Tren_{linea.nombre}_{linea.trenesActivos}";
        Tren scriptTren = objTren.AddComponent<Tren>();
        scriptTren.ConfigurarConvoy(
            prefabLocomotora,
            prefabVagonPasajeros,
            prefabConector,
            Mathf.Max(0, linea.vagonesPorConvoy),
            largoLocomotora,
            largoVagon,
            ConfiguracionEscala.SeparacionAcopleModulos
        );
        scriptTren.ConfigurarComposicion(unidadesPorTren, ConfiguracionEscala.SeparacionEntreUnidades, ajustarModelosAlLargo);
        scriptTren.Inicializar(linea, linea.colorLinea, usarCarrilInverso, esperarTurnoInicial);

        Debug.Log($"Tren #{linea.trenesActivos} despachado en {linea.nombre}.");
    }

    private void DespacharTrenEnCorredor(LineaFerroviaria linea)
    {
        if (!linea.corredor.HayAndenLibre(out _, out _))
        {
            Debug.LogWarning($"No hay andenes libres en las terminales de {linea.nombre} (máximo 4 trenes: 2 por terminal).");
            return;
        }

        GameObject objTren = new GameObject($"Tren_{linea.nombre}_{linea.trenesActivos + 1}");
        Tren scriptTren = objTren.AddComponent<Tren>();
        scriptTren.ConfigurarConvoy(
            prefabLocomotora,
            prefabVagonPasajeros,
            prefabConector,
            Mathf.Max(0, linea.vagonesPorConvoy),
            largoLocomotora,
            largoVagon,
            ConfiguracionEscala.SeparacionAcopleModulos
        );
        scriptTren.ConfigurarComposicion(unidadesPorTren, ConfiguracionEscala.SeparacionEntreUnidades, ajustarModelosAlLargo);

        if (!scriptTren.InicializarEnCorredor(linea, linea.corredor, linea.colorLinea))
        {
            Destroy(objTren);
            Debug.LogWarning($"No se pudo colocar el tren en {linea.nombre}.");
            return;
        }

        presupuesto -= costoTren;
        linea.trenesActivos++;
        Debug.Log($"Tren #{linea.trenesActivos} despachado en {linea.nombre}.");
    }

    /// <summary>Largo total del convoy según los modelos 3D reales (o los largos configurados si no hay prefab).</summary>
    private float LongitudConvoyEstimada(LineaFerroviaria linea)
    {
        float largoLoco = Tren.MedirLargoPrefab(prefabLocomotora, largoLocomotora);
        float largoCoche = Tren.MedirLargoPrefab(prefabVagonPasajeros, largoVagon);
        int unidades = Mathf.Max(unidadesPorTren, unidadesMaximasParaAndenes);
        return Tren.CalcularLargoTotal(
            largoLoco, largoCoche, Mathf.Max(0, linea.vagonesPorConvoy), unidades,
            ConfiguracionEscala.SeparacionAcopleModulos, ConfiguracionEscala.SeparacionEntreUnidades);
    }

    private void CrearVisualPermanenteLinea(LineaFerroviaria linea)
    {
        if (linea.puntosRutaFisica.Count >= 2)
        {
            GameObject objVis = new GameObject($"Visual_{linea.nombre}_Principal");
            objVis.transform.SetParent(transform);
            LineRenderer lr = objVis.AddComponent<LineRenderer>();
            ConfigurarVisualLinea(lr, linea.colorLinea, linea.puntosRutaFisica);
            linea.visualPermanente = lr;
        }

        if (linea.puntosRutaFisicaInversa != null && linea.puntosRutaFisicaInversa.Count >= 2)
        {
            GameObject objVisInv = new GameObject($"Visual_{linea.nombre}_Paralelo");
            objVisInv.transform.SetParent(transform);
            LineRenderer lrInv = objVisInv.AddComponent<LineRenderer>();
            ConfigurarVisualLinea(lrInv, linea.colorLinea, linea.puntosRutaFisicaInversa);
            linea.visualPermanenteInverso = lrInv;
        }
    }

    private void ConfigurarVisualLinea(LineRenderer lr, Color col, List<Vector3> pts)
    {
        lr.startWidth = 0.28f;
        lr.endWidth = 0.28f;
        lr.material = new Material(Shader.Find("Sprites/Default"));
        lr.startColor = col;
        lr.endColor = col;
        lr.positionCount = pts.Count;

        for (int i = 0; i < pts.Count; i++)
            lr.SetPosition(i, pts[i] + Vector3.up * 0.03f);
    }

    private void AplicarRutasCrucesConectados(List<Vector3> ruta)
    {
        if (ruta == null || ruta.Count < 2) return;

        foreach (CruceX cruce in ConstructorCruces.CrucesConstruidos)
        {
            if (cruce == null || !cruce.TieneAnclajes) continue;

            for (int origen = 1; origen <= 2; origen++)
            {
                for (int destino = 1; destino <= 2; destino++)
                {
                    List<Vector3> rutaPrefab = cruce.ObtenerRuta(origen, destino);
                    if (rutaPrefab.Count < 2) continue;

                    int indiceInicio = IndicePuntoMasCercano(ruta, rutaPrefab[0]);
                    int indiceFin = IndicePuntoMasCercano(ruta, rutaPrefab[rutaPrefab.Count - 1]);
                    if (DistanciaHorizontal(ruta[indiceInicio], rutaPrefab[0]) > 2.5f ||
                        DistanciaHorizontal(ruta[indiceFin], rutaPrefab[rutaPrefab.Count - 1]) > 2.5f ||
                        indiceInicio == indiceFin)
                        continue;

                    if (indiceInicio > indiceFin)
                    {
                        rutaPrefab.Reverse();
                        int temporal = indiceInicio;
                        indiceInicio = indiceFin;
                        indiceFin = temporal;
                    }

                    ruta.RemoveRange(indiceInicio, indiceFin - indiceInicio + 1);
                    ruta.InsertRange(indiceInicio, rutaPrefab);
                }
            }
        }
    }

    private TramoVia ObtenerTramoExtremo(TramoVia tramoBase, bool buscarHaciaFin)
    {
        TramoVia actual = tramoBase;
        HashSet<TramoVia> visitados = new HashSet<TramoVia> { actual };

        while (true)
        {
            List<TramoVia> siguientes = buscarHaciaFin ? actual.tramosConectadosFin : actual.tramosConectadosInicio;
            TramoVia candidato = siguientes.Find(t => t.tipoVia == TipoVia.ViaDoble && !visitados.Contains(t));
            if (candidato == null) break;
            visitados.Add(candidato);
            actual = candidato;
        }
        return actual;
    }

    private List<Vector3> RecortarPuntosEntreEstaciones(List<Vector3> caminoBruto, Vector3 posOrigen, Vector3 posDestino, int puntosTramoOrigen, int puntosTramoDestino)
    {
        if (caminoBruto.Count < 2) return caminoBruto;

        int idxInicio = 0;
        float minDistIni = float.MaxValue;
        int limiteBusquedaIni = Mathf.Min(caminoBruto.Count, Mathf.Max(35, puntosTramoOrigen));
        for (int i = 0; i < limiteBusquedaIni; i++)
        {
            float d = Vector3.Distance(new Vector3(caminoBruto[i].x, 0, caminoBruto[i].z), new Vector3(posOrigen.x, 0, posOrigen.z));
            if (d < minDistIni) { minDistIni = d; idxInicio = i; }
        }

        int idxFin = caminoBruto.Count - 1;
        float minDistFin = float.MaxValue;
        int inicioBusquedaFin = Mathf.Max(idxInicio + 1, caminoBruto.Count - Mathf.Max(35, puntosTramoDestino));
        for (int i = inicioBusquedaFin; i < caminoBruto.Count; i++)
        {
            float d = Vector3.Distance(new Vector3(caminoBruto[i].x, 0, caminoBruto[i].z), new Vector3(posDestino.x, 0, posDestino.z));
            if (d < minDistFin) { minDistFin = d; idxFin = i; }
        }

        List<Vector3> recortado = new List<Vector3>();
        for (int i = idxInicio; i <= idxFin; i++)
            recortado.Add(caminoBruto[i]);

        return recortado;
    }

    private bool BuscarRutaSobreRieles(Estacion origen, Estacion destino, out List<Vector3> puntosRuta, out List<Vector3> puntosRutaInversa, out string motivoError)
    {
        puntosRuta = new List<Vector3>();
        puntosRutaInversa = new List<Vector3>();
        motivoError = "No hay rieles conectando estas estaciones";

        if (origen == null || destino == null || origen.tramoAsociado == null || destino.tramoAsociado == null)
            return false;

        Queue<(TramoVia tramo, bool haciaFin, List<Vector3> caminoIda, List<Vector3> caminoVuelta, bool todoViaDoble, int saltos)> cola =
            new Queue<(TramoVia, bool, List<Vector3>, List<Vector3>, bool, int)>();
        HashSet<(TramoVia, bool)> visitados = new HashSet<(TramoVia, bool)>();

        bool origenEsDoble = origen.tramoAsociado.tipoVia == TipoVia.ViaDoble;
        cola.Enqueue((
            origen.tramoAsociado,
            true,
            new List<Vector3>(origen.tramoAsociado.puntosCarrilIda),
            origenEsDoble ? new List<Vector3>(origen.tramoAsociado.puntosCarrilVuelta) : new List<Vector3>(),
            origenEsDoble,
            0));

        if (origenEsDoble)
        {
            List<Vector3> invIda = new List<Vector3>(origen.tramoAsociado.puntosCarrilVuelta);
            invIda.Reverse();
            List<Vector3> invVuelta = new List<Vector3>(origen.tramoAsociado.puntosCarrilIda);
            invVuelta.Reverse();
            cola.Enqueue((origen.tramoAsociado, false, invIda, invVuelta, true, 0));
        }

        while (cola.Count > 0)
        {
            var actual = cola.Dequeue();

            if (actual.saltos > 0 && actual.tramo == destino.tramoAsociado)
            {
                puntosRuta = RecortarPuntosEntreEstaciones(actual.caminoIda, origen.PuntoVia, destino.PuntoVia, origen.tramoAsociado.puntosCarrilIda.Count, destino.tramoAsociado.puntosCarrilIda.Count);
                if (actual.todoViaDoble && actual.caminoVuelta.Count >= 2)
                {
                    List<Vector3> recortadoVuelta = RecortarPuntosEntreEstaciones(actual.caminoVuelta, origen.PuntoVia, destino.PuntoVia, origen.tramoAsociado.puntosCarrilIda.Count, destino.tramoAsociado.puntosCarrilIda.Count);
                    recortadoVuelta.Reverse();
                    puntosRutaInversa = recortadoVuelta;
                }
                AplicarRutasCrucesConectados(puntosRuta);
                AplicarRutasCrucesConectados(puntosRutaInversa);
                motivoError = "";
                return puntosRuta.Count >= 2;
            }

            if (actual.saltos == 0 && actual.tramo == destino.tramoAsociado)
            {
                List<Vector3> posible = RecortarPuntosEntreEstaciones(actual.caminoIda, origen.PuntoVia, destino.PuntoVia, origen.tramoAsociado.puntosCarrilIda.Count, destino.tramoAsociado.puntosCarrilIda.Count);
                if (posible.Count >= 3)
                {
                    puntosRuta = posible;
                    if (actual.todoViaDoble && actual.caminoVuelta.Count >= 2)
                    {
                        List<Vector3> recortadoVuelta = RecortarPuntosEntreEstaciones(actual.caminoVuelta, origen.PuntoVia, destino.PuntoVia, origen.tramoAsociado.puntosCarrilIda.Count, destino.tramoAsociado.puntosCarrilIda.Count);
                        recortadoVuelta.Reverse();
                        puntosRutaInversa = recortadoVuelta;
                    }
                    AplicarRutasCrucesConectados(puntosRuta);
                    AplicarRutasCrucesConectados(puntosRutaInversa);
                    motivoError = "";
                    return true;
                }
                else if (!origenEsDoble)
                {
                    motivoError = "Sentido contrario en Vía Simple";
                }
            }

            List<TramoVia> vecinos = actual.haciaFin ? actual.tramo.tramosConectadosFin : actual.tramo.tramosConectadosInicio;
            foreach (var sig in vecinos)
            {
                bool conectadoAlInicioDeSig = sig.tramosConectadosInicio.Contains(actual.tramo);
                bool conectadoAlFinDeSig = sig.tramosConectadosFin.Contains(actual.tramo);
                bool sigEsDoble = sig.tipoVia == TipoVia.ViaDoble;

                if (conectadoAlInicioDeSig && !visitados.Contains((sig, true)))
                {
                    visitados.Add((sig, true));
                    var nuevoCaminoIda = new List<Vector3>(actual.caminoIda);
                    nuevoCaminoIda.AddRange(sig.puntosCarrilIda);

                    var nuevoCaminoVuelta = new List<Vector3>(actual.caminoVuelta);
                    if (actual.todoViaDoble && sigEsDoble)
                        nuevoCaminoVuelta.AddRange(sig.puntosCarrilVuelta);

                    cola.Enqueue((sig, true, nuevoCaminoIda, nuevoCaminoVuelta, actual.todoViaDoble && sigEsDoble, actual.saltos + 1));
                }

                if (conectadoAlFinDeSig)
                {
                    if (sigEsDoble && !visitados.Contains((sig, false)))
                    {
                        visitados.Add((sig, false));
                        var nuevoCaminoIda = new List<Vector3>(actual.caminoIda);
                        var ptsRev = new List<Vector3>(sig.puntosCarrilVuelta);
                        ptsRev.Reverse();
                        nuevoCaminoIda.AddRange(ptsRev);

                        var nuevoCaminoVuelta = new List<Vector3>(actual.caminoVuelta);
                        if (actual.todoViaDoble)
                        {
                            var ptsIdaRev = new List<Vector3>(sig.puntosCarrilIda);
                            ptsIdaRev.Reverse();
                            nuevoCaminoVuelta.AddRange(ptsIdaRev);
                        }

                        cola.Enqueue((sig, false, nuevoCaminoIda, nuevoCaminoVuelta, actual.todoViaDoble, actual.saltos + 1));
                    }
                    else if (!sigEsDoble)
                    {
                        motivoError = "Vía Simple en sentido contrario";
                    }
                }
            }
        }

        return false;
    }

    private void ActualizarHoverEstaciones(Vector3 puntoSuelo)
    {
        Estacion nuevaHover = null;
        float minDist = ConfiguracionEscala.LargoEstacion * 0.5f + 2.0f;
        foreach (var est in FindObjectsByType<Estacion>(FindObjectsSortMode.None))
        {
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

    // =====================================================================
    //  API PARA LA INTERFAZ (Canvas) — para conectar el nuevo HUD
    // =====================================================================

    public struct RutaFlecha
    {
        public List<Vector3> puntos;
        public Color color;
    }

    public float Presupuesto => presupuesto;
    public ModoHerramienta ModoActual => modoActual;
    public IReadOnlyList<LineaFerroviaria> Lineas => lineas;
    public int IndiceLineaInspeccionada => indiceLineaInspeccionada;
    public int MaxVagones => MaxVagonesPorLinea;
    public ConstructorVias Vias => constructorVias;
    public float CostoTren => costoTren;
    public float CostoEstacion => constructorEstaciones != null ? constructorEstaciones.costoEstacion : 0f;
    public float CostoCruceX => constructorCruces != null ? constructorCruces.CostoCruceX : 0f;
    public float CostoDesvio => constructorDesvios != null ? constructorDesvios.CostoDesvio : 0f;
    public float LargoLocomotora => largoLocomotora;
    public float LargoVagon => largoVagon;
    public int UnidadesPorTren => unidadesPorTren;

    public void AgregarPresupuesto(float cantidad)
    {
        presupuesto += cantidad;
    }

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

    public void InspeccionarLinea(int indice)
    {
        if (indice < 0 || indice >= lineas.Count) return;
        indiceLineaInspeccionada = indiceLineaInspeccionada == indice ? -1 : indice;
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

    /// <summary>Rutas sobre las que hay que dibujar flechas de sentido (línea inspeccionada o vista previa al trazar).</summary>
    public void ObtenerRutasFlechas(List<RutaFlecha> salida)
    {
        salida.Clear();

        if (indiceLineaInspeccionada >= 0 && indiceLineaInspeccionada < lineas.Count && lineas[indiceLineaInspeccionada].cerrada)
        {
            LineaFerroviaria lin = lineas[indiceLineaInspeccionada];
            if (lin.puntosRutaFisica.Count >= 4)
                salida.Add(new RutaFlecha { puntos = lin.puntosRutaFisica, color = lin.colorLinea });
            if (lin.puntosRutaFisicaInversa != null && lin.puntosRutaFisicaInversa.Count >= 4)
                salida.Add(new RutaFlecha { puntos = lin.puntosRutaFisicaInversa, color = lin.colorLinea });
        }
        else if (modoActual == ModoHerramienta.TrazarLinea && indicadorConexionLR != null && indicadorConexionLR.enabled)
        {
            Color col = conexionPreviewValida ? Color.green : Color.red;
            if (puntosPreviewConexion.Count >= 4)
                salida.Add(new RutaFlecha { puntos = puntosPreviewConexion, color = col });
            if (puntosPreviewConexionInversa.Count >= 4)
                salida.Add(new RutaFlecha { puntos = puntosPreviewConexionInversa, color = col });
        }
    }
}

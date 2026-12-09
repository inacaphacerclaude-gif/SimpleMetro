using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// HUD flotante con velocímetro. Se muestra solo cuando la cámara sigue a un tren.
/// Se construye por código para no depender de prefabs de UI.
/// </summary>
public class HUDVelocimetro : MonoBehaviour
{
    [Header("Referencias (opcionales)")]
    [SerializeField] private CamaraCenital camara;
    [SerializeField] private Canvas canvas;

    [Header("Apariencia")]
    [SerializeField] private Color colorFondo = new Color(0.08f, 0.1f, 0.12f, 0.85f);
    [SerializeField] private Color colorAcento = new Color(0.2f, 0.85f, 1f, 1f);
    [SerializeField] private Color colorTexto = new Color(0.92f, 0.95f, 1f);
    [SerializeField] private Vector2 tamanoPanel = new Vector2(330f, 300f);
    [SerializeField] private Vector2 margenDerechaInferior = new Vector2(20f, 20f);

    private ControladorTren trenActual;
    private float velocidadSuavizada;
    private GameObject panelGO;
    private Text textoVelocidad;
    private Text textoLinea;
    private Text textoDestino;
    private Text textoEstado;
    private Text textoFrenado;
    private Text textoCanton;
    private Text textoComposicion;
    private Image barraProgreso;
    private static HUDVelocimetro instancia;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void CrearAutomaticamente()
    {
        if (FindFirstObjectByType<HUDVelocimetro>() != null ||
            FindFirstObjectByType<CamaraCenital>() == null)
            return;

        new GameObject(nameof(HUDVelocimetro)).AddComponent<HUDVelocimetro>();
    }

    void Awake()
    {
        if (instancia != null && instancia != this)
        {
            Destroy(this);
            return;
        }
        instancia = this;

        if (canvas == null)
            canvas = FindFirstObjectByType<Canvas>();
        if (canvas == null)
            canvas = CrearCanvas();

        if (camara == null)
            camara = FindFirstObjectByType<CamaraCenital>();

        ConstruirUI();

        if (camara != null)
        {
            camara.OnControladorTrenSeguidoCambiado += CambiarTren;
            if (camara.Siguiendo && camara.ObjetivoSeguimiento != null)
                CambiarTren(camara.ControladorTrenSeguido);
        }
    }

    void OnDestroy()
    {
        if (camara != null)
            camara.OnControladorTrenSeguidoCambiado -= CambiarTren;
        if (instancia == this)
            instancia = null;
    }

    private Canvas CrearCanvas()
    {
        GameObject go = new GameObject("CanvasHUDVelocimetro");
        Canvas nuevoCanvas = go.AddComponent<Canvas>();
        nuevoCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        nuevoCanvas.sortingOrder = 100;
        go.AddComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        go.AddComponent<GraphicRaycaster>();
        DontDestroyOnLoad(go);
        return nuevoCanvas;
    }

    private void ConstruirUI()
    {
        panelGO = new GameObject("PanelVelocimetro", typeof(RectTransform), typeof(Image));
        panelGO.transform.SetParent(canvas.transform, false);
        RectTransform panel = panelGO.GetComponent<RectTransform>();
        panel.anchorMin = new Vector2(1f, 0f);
        panel.anchorMax = new Vector2(1f, 0f);
        panel.pivot = new Vector2(1f, 0f);
        panel.sizeDelta = tamanoPanel;
        panel.anchoredPosition = new Vector2(-margenDerechaInferior.x, margenDerechaInferior.y);

        Image fondo = panelGO.GetComponent<Image>();
        fondo.color = colorFondo;
        fondo.raycastTarget = false;

        textoVelocidad = CrearTexto(panel, "Velocidad", "0", 38, TextAnchor.MiddleCenter, colorTexto);
        AjustarRect(textoVelocidad.rectTransform, new Vector2(0f, 0.68f), new Vector2(0.65f, 1f));

        Text textoUnidad = CrearTexto(panel, "Unidad", "km/h", 14, TextAnchor.LowerLeft, colorAcento);
        AjustarRect(textoUnidad.rectTransform, new Vector2(0.62f, 0.72f), new Vector2(1f, 0.88f));

        GameObject barraFondoGO = new GameObject("BarraFondo", typeof(RectTransform), typeof(Image));
        barraFondoGO.transform.SetParent(panel, false);
        RectTransform rtFondo = barraFondoGO.GetComponent<RectTransform>();
        AjustarRect(rtFondo, new Vector2(0.06f, 0.62f), new Vector2(0.94f, 0.66f));
        Image imagenFondoBarra = barraFondoGO.GetComponent<Image>();
        imagenFondoBarra.color = new Color(1f, 1f, 1f, 0.12f);
        imagenFondoBarra.raycastTarget = false;

        GameObject barraGO = new GameObject("BarraRelleno", typeof(RectTransform), typeof(Image));
        barraGO.transform.SetParent(barraFondoGO.transform, false);
        RectTransform rtBarra = barraGO.GetComponent<RectTransform>();
        AjustarRect(rtBarra, Vector2.zero, Vector2.one);
        barraProgreso = barraGO.GetComponent<Image>();
        barraProgreso.color = colorAcento;
        barraProgreso.raycastTarget = false;
        barraProgreso.type = Image.Type.Filled;
        barraProgreso.fillMethod = Image.FillMethod.Horizontal;
        barraProgreso.fillOrigin = (int)Image.OriginHorizontal.Left;

        textoLinea = CrearTexto(panel, "Autorizacion", "Autorización CTC", 12, TextAnchor.MiddleLeft, colorAcento);
        AjustarRect(textoLinea.rectTransform, new Vector2(0.06f, 0.56f), new Vector2(0.94f, 0.62f));

        textoDestino = CrearTexto(panel, "Sentido", "Sentido: —", 10, TextAnchor.MiddleLeft, colorTexto);
        AjustarRect(textoDestino.rectTransform, new Vector2(0.06f, 0.50f), new Vector2(0.94f, 0.56f));

        textoEstado = CrearTexto(
            panel, "Estado", "", 10, TextAnchor.LowerLeft, new Color(1f, 1f, 1f, 0.7f));
        AjustarRect(textoEstado.rectTransform, new Vector2(0.06f, 0.44f), new Vector2(0.94f, 0.50f));

        textoFrenado = CrearTexto(panel, "DistanciaFrenado", "", 11, TextAnchor.MiddleLeft, colorTexto);
        AjustarRect(textoFrenado.rectTransform, new Vector2(0.06f, 0.37f), new Vector2(0.94f, 0.44f));

        textoCanton = CrearTexto(panel, "BloqueLimitante", "", 11, TextAnchor.MiddleLeft, colorAcento);
        AjustarRect(textoCanton.rectTransform, new Vector2(0.06f, 0.30f), new Vector2(0.94f, 0.37f));

        textoComposicion = CrearTexto(panel, "MotivoLimite", "", 10, TextAnchor.UpperLeft, colorTexto);
        AjustarRect(textoComposicion.rectTransform, new Vector2(0.06f, 0.03f), new Vector2(0.94f, 0.29f));

        panelGO.SetActive(false);
    }

    private static void AjustarRect(RectTransform rect, Vector2 anclaMin, Vector2 anclaMax)
    {
        rect.anchorMin = anclaMin;
        rect.anchorMax = anclaMax;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    private Text CrearTexto(Transform padre, string nombre, string valor, int tamano, TextAnchor anclaje, Color color)
    {
        GameObject go = new GameObject(nombre, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(padre, false);
        Text texto = go.GetComponent<Text>();
        texto.text = valor;
        texto.fontSize = tamano;
        texto.alignment = anclaje;
        texto.color = color;
        texto.raycastTarget = false;
        texto.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (texto.font == null)
            texto.font = Font.CreateDynamicFontFromOSFont("Arial", tamano);
        return texto;
    }

    private void CambiarTren(ControladorTren tren)
    {
        trenActual = tren != null && tren.Inicializado ? tren : null;
        panelGO.SetActive(trenActual != null);
        if (trenActual != null)
        {
            velocidadSuavizada = trenActual.VelocidadActualMs * 3.6f;
            textoLinea.text = "Autorización CTC: pendiente";
        }
    }

    void Update()
    {
        if (trenActual == null)
        {
            if (panelGO.activeSelf)
                panelGO.SetActive(false);
            return;
        }

        CentroControlTrafico ctc = CentroControlTrafico.Instancia;
        AutorizacionMovimiento autorizacion = ctc != null
            ? ctc.ObtenerAutorizacion(trenActual.Id)
            : default(AutorizacionMovimiento);
        float velocidadKmh = trenActual.VelocidadActualMs * 3.6f;
        float velocidadMaximaConvoyKmh = trenActual.VelocidadMaximaConvoyMs * 3.6f;
        velocidadSuavizada = Mathf.Lerp(
            velocidadSuavizada,
            velocidadKmh,
            Time.deltaTime * ConfiguracionEscala.VelocimetroSuavizado);

        textoVelocidad.text = Mathf.RoundToInt(velocidadSuavizada).ToString();
        textoDestino.text = string.Format(
            "Sentido: {0} | Máx. convoy: {1:F0} km/h",
            trenActual.SentidoMarcha > 0 ? "ida (+)" : "retorno (-)",
            velocidadMaximaConvoyKmh);
        textoLinea.text = autorizacion.Valida
            ? $"Autorización CTC: válida ({autorizacion.VelocidadMaximaMs * 3.6f:F0} km/h)"
            : "Autorización CTC: denegada";
        if (ctc == null)
            textoEstado.text = "Centro de control no disponible.";
        else if (autorizacion.Valida)
            textoEstado.text = "Movimiento autorizado.";
        else
            textoEstado.text = autorizacion.MotivoLimite;
        textoFrenado.text = autorizacion.Valida
            ? $"Frenado: {trenActual.CalcularDistanciaFrenadoActual():F0} m | Libre: {autorizacion.DistanciaLibreMetros:F0} m"
            : $"Frenado: {trenActual.CalcularDistanciaFrenadoActual():F0} m | Distancia libre: —";
        textoCanton.text = "Bloque limitante: " + (autorizacion.BloqueLimitanteId ?? "—");
        textoComposicion.text = autorizacion.Valida
            ? autorizacion.MotivoLimite
            : "El convoy permanece detenido hasta recibir una autorización válida.";
        barraProgreso.fillAmount = trenActual.VelocidadMaximaConvoyMs > 0f
            ? Mathf.Clamp01(trenActual.VelocidadActualMs / trenActual.VelocidadMaximaConvoyMs)
            : 0f;
    }
}

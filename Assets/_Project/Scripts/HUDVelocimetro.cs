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
    // Reducimos el tamaño base de 320x190 a 220x130
    [SerializeField] private Vector2 tamanoPanel = new Vector2(220f, 130f);
    [SerializeField] private Vector2 margenDerechaInferior = new Vector2(20f, 20f);

    private Tren trenActual;
    private float velocidadSuavizada;
    private GameObject panelGO;
    private Text textoVelocidad;
    private Text textoLinea;
    private Text textoDestino;
    private Text textoEstado;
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
            Destroy(gameObject);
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
            camara.OnTrenSeguidoCambiado += CambiarTren;
            if (camara.Siguiendo && camara.ObjetivoSeguimiento != null)
                CambiarTren(camara.ObjetivoSeguimiento.GetComponentInParent<Tren>());
        }
    }

    void OnDestroy()
    {
        if (camara != null)
            camara.OnTrenSeguidoCambiado -= CambiarTren;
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
        AjustarRect(textoVelocidad.rectTransform, new Vector2(0f, 0.55f), new Vector2(0.65f, 1f));

        Text textoUnidad = CrearTexto(panel, "Unidad", "km/h", 14, TextAnchor.LowerLeft, colorAcento);
        AjustarRect(textoUnidad.rectTransform, new Vector2(0.62f, 0.55f), new Vector2(1f, 0.75f));

        GameObject barraFondoGO = new GameObject("BarraFondo", typeof(RectTransform), typeof(Image));
        barraFondoGO.transform.SetParent(panel, false);
        RectTransform rtFondo = barraFondoGO.GetComponent<RectTransform>();
        AjustarRect(rtFondo, new Vector2(0.06f, 0.42f), new Vector2(0.94f, 0.48f));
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

        textoLinea = CrearTexto(panel, "Linea", "Línea", 12, TextAnchor.MiddleLeft, colorAcento);
        AjustarRect(textoLinea.rectTransform, new Vector2(0.06f, 0.20f), new Vector2(0.94f, 0.36f));

        textoDestino = CrearTexto(panel, "Destino", "Destino: —", 10, TextAnchor.MiddleLeft, colorTexto);
        AjustarRect(textoDestino.rectTransform, new Vector2(0.06f, 0.08f), new Vector2(0.94f, 0.20f));

        textoEstado = CrearTexto(
            panel, "Estado", "", 10, TextAnchor.LowerLeft, new Color(1f, 1f, 1f, 0.7f));
        AjustarRect(textoEstado.rectTransform, new Vector2(0.06f, 0f), new Vector2(0.94f, 0.08f));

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

    private void CambiarTren(Tren tren)
    {
        trenActual = tren;
        panelGO.SetActive(tren != null);
        if (tren != null)
        {
            velocidadSuavizada = tren.VelocidadKmh;
            textoLinea.text = tren.LineaAsignada != null ? tren.LineaAsignada.nombre : "Línea";
        }
    }

    void Update()
    {
        if (trenActual == null)
            return;

        velocidadSuavizada = Mathf.Lerp(
            velocidadSuavizada,
            trenActual.VelocidadKmh,
            Time.deltaTime * ConfiguracionEscala.VelocimetroSuavizado);

        textoVelocidad.text = Mathf.RoundToInt(velocidadSuavizada).ToString();
        textoDestino.text = "Próxima: " + trenActual.SiguienteParadaNombre;
        textoEstado.text = trenActual.EstadoTexto;
        barraProgreso.fillAmount = trenActual.ProgresoRecorrido;
    }
}

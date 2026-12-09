using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>
/// HUD básico generado 100 % por código. Se crea solo si hay un GestorLineas en la escena.
/// - Arriba izquierda: presupuesto.
/// - Abajo izquierda: martillo (abre/cierra el menú) + modos de construcción y línea.
/// - Sobre el menú: barra de contexto (nombre de la herramienta, estado y botones propios del modo).
/// - Arriba derecha: panel de líneas (vagones antes de cerrar, despachar tren después).
///
/// Sprites opcionales (PNG con Texture Type = Sprite, en Assets/Resources/HUD/):
///   icono_martillo   -> reemplaza el martillo dibujado por código
///   icono_tren       -> reemplaza el tren del encabezado del panel de líneas
/// Si no existen, se usan los dibujos generados.
/// </summary>
public class HudBasico : MonoBehaviour
{
    // Colores tomados de las maquetas (crema + verde azulado + tinta oscura)
    private static readonly Color Crema = new Color(0.965f, 0.949f, 0.902f);
    private static readonly Color Verde = new Color(0.086f, 0.384f, 0.430f);
    private static readonly Color Tinta = new Color(0.10f, 0.10f, 0.10f);
    private static readonly Color Rojo = new Color(0.78f, 0.18f, 0.18f);
    private static readonly Color Acierto = new Color(0.10f, 0.50f, 0.20f);

    private const int NodosMenu = 5;
    private static readonly string[] NombresModo = { "Vías", "Estaciones", "Cruces X", "Desvíos", "Línea" };
    private static readonly string[] TitulosModo =
        { "Construir vías", "Construir estaciones", "Construir cruces en X", "Construir desvíos", "Trazar línea" };

    private class Fila
    {
        public Text nombre;
        public Text info;
        public GameObject botonesAbierta;
        public GameObject botonDespachar;
        public Button botonDespacharControl;
        public Text etiquetaDespacho;
        public LineaFerroviaria linea;
    }

    private GestorLineas gestor;
    private Font fuente;
    private RectTransform raiz;
    private static Sprite spRedondeado;
    private static Sprite spCirculo;

    private Text txtPresupuesto;
    private string presupuestoMostrado = "";

    private bool menuAbierto = true;
    private GameObject menuNodos;
    private readonly List<Image> circulosNodos = new List<Image>();

    private Text txtTitulo;
    private Text txtEstado;
    private GameObject grupoVias;
    private GameObject grupoLinea;
    private Text txtTipoVia;

    private RectTransform contenedorFilas;
    private readonly List<Fila> filas = new List<Fila>();
    private int firmaLineas = -1;
    private GameObject textoSinLineas;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void CrearAutomaticamente()
    {
        if (FindFirstObjectByType<HudBasico>() != null) return;
        if (FindFirstObjectByType<GestorLineas>() == null) return;
        new GameObject("HudBasico").AddComponent<HudBasico>();
    }

    void Start()
    {
        gestor = FindFirstObjectByType<GestorLineas>();
        if (gestor == null) { enabled = false; return; }

        fuente = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (fuente == null) fuente = Font.CreateDynamicFontFromOSFont("Arial", 16);
        if (spRedondeado == null) spRedondeado = CrearRedondeado(64, 16, true);
        if (spCirculo == null) spCirculo = CrearRedondeado(64, 32, false);

        AsegurarEventSystem();
        CrearCanvas();
        ConstruirPresupuesto();
        ConstruirMenuConstruccion();
        ConstruirBarraContexto();
        ConstruirPanelLineas();
    }

    void Update()
    {
        if (gestor == null) return;
        ActualizarPresupuesto();
        ActualizarModo();
        ActualizarLineas();
    }

    // =====================================================================
    //  BASE
    // =====================================================================

    private void AsegurarEventSystem()
    {
        if (FindFirstObjectByType<EventSystem>() != null) return;
        GameObject go = new GameObject("EventSystem", typeof(EventSystem));
        InputSystemUIInputModule modulo = go.AddComponent<InputSystemUIInputModule>();
        modulo.AssignDefaultActions();
    }

    private void CrearCanvas()
    {
        GameObject goCanvas = new GameObject("CanvasHUD");
        goCanvas.transform.SetParent(transform, false);
        Canvas canvas = goCanvas.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 10;
        CanvasScaler escala = goCanvas.AddComponent<CanvasScaler>();
        escala.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        escala.referenceResolution = new Vector2(1920f, 1080f);
        escala.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        escala.matchWidthOrHeight = 0.5f;
        goCanvas.AddComponent<GraphicRaycaster>();
        raiz = goCanvas.GetComponent<RectTransform>();
    }

    // =====================================================================
    //  PRESUPUESTO (arriba izquierda)
    // =====================================================================

    private void ConstruirPresupuesto()
    {
        Image panel = PanelBorde("Presupuesto", raiz, Verde, Crema, 4f);
        Fijar(panel.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20f, -20f), new Vector2(290f, 74f));

        Text titulo = Texto("Titulo", panel.transform, "PRESUPUESTO", 13, Verde, TextAnchor.UpperLeft);
        Fijar(titulo.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -10f), new Vector2(250f, 20f));

        txtPresupuesto = Texto("Valor", panel.transform, "$0", 30, Tinta, TextAnchor.LowerLeft);
        Fijar(txtPresupuesto.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(18f, 8f), new Vector2(255f, 40f));
    }

    private void ActualizarPresupuesto()
    {
        string nuevo = "$" + gestor.Presupuesto.ToString("N0");
        if (nuevo == presupuestoMostrado) return;
        presupuestoMostrado = nuevo;
        txtPresupuesto.text = nuevo;
    }

    // =====================================================================
    //  MENÚ DE CONSTRUCCIÓN (abajo izquierda): martillo + línea con 5 nodos
    // =====================================================================

    private void ConstruirMenuConstruccion()
    {
        RectTransform zona = Nodo("MenuConstruccion", raiz);
        Fijar(zona, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(20f, 20f), new Vector2(760f, 100f));

        // Línea y nodos (se dibujan detrás del martillo)
        menuNodos = Nodo("Nodos", zona).gameObject;
        RectTransform contNodos = menuNodos.GetComponent<RectTransform>();
        Estirar(contNodos, 0f);

        Image linea = Imagen("Linea", contNodos, Tinta, spRedondeado, false);
        Fijar(linea.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(60f, 14f), new Vector2(670f, 6f));

        circulosNodos.Clear();
        for (int i = 0; i < NodosMenu; i++)
        {
            int indice = i;
            Button nodo = Boton("Nodo_" + NombresModo[i], contNodos, spCirculo, Tinta, () => SeleccionarNodo(indice));
            Fijar((RectTransform)nodo.transform, new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(125f + i * 130f, 14f), new Vector2(46f, 46f));
            circulosNodos.Add(nodo.targetGraphic as Image);

            Text etiqueta = Texto("Etiqueta", nodo.transform, NombresModo[i], 17, Color.white, TextAnchor.UpperCenter);
            etiqueta.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.9f);
            Fijar(etiqueta.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 1f), new Vector2(0f, -4f), new Vector2(120f, 24f));
        }

        // Martillo (abre/cierra el menú)
        Button martillo = Boton("Martillo", zona, spCirculo, Crema, AlternarMenu);
        RectTransform rtM = (RectTransform)martillo.transform;
        Fijar(rtM, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 14f), new Vector2(84f, 84f));
        Image aro = Imagen("Aro", martillo.transform, Tinta, spCirculo, false, false);
        Estirar(aro.rectTransform, 0f);
        Image fondo = Imagen("Fondo", martillo.transform, Crema, spCirculo, false, false);
        Estirar(fondo.rectTransform, 4f);
        DibujarMartillo(martillo.transform);
    }

    private void DibujarMartillo(Transform padre)
    {
        Sprite icono = Resources.Load<Sprite>("HUD/icono_martillo");
        if (icono != null)
        {
            Image img = Imagen("Icono", padre, Color.white, icono, false, false);
            img.preserveAspect = true;
            Estirar(img.rectTransform, 16f);
            return;
        }

        Image mango = Imagen("Mango", padre, Tinta, spRedondeado, true, false);
        Fijar(mango.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(4f, -4f), new Vector2(10f, 46f));
        mango.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);

        Image cabeza = Imagen("Cabeza", padre, Tinta, spRedondeado, true, false);
        Fijar(cabeza.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-10f, 16f), new Vector2(36f, 15f));
        cabeza.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
    }

    private void AlternarMenu()
    {
        menuAbierto = !menuAbierto;
        menuNodos.SetActive(menuAbierto);
    }

    private void SeleccionarNodo(int indice)
    {
        gestor.SeleccionarModo((ModoHerramienta)indice);
    }

    // =====================================================================
    //  BARRA DE CONTEXTO (sobre el menú)
    // =====================================================================

    private void ConstruirBarraContexto()
    {
        Image panel = PanelBorde("Contexto", raiz, Verde, Crema, 4f);
        Fijar(panel.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(20f, 140f), new Vector2(760f, 104f));

        txtTitulo = Texto("Titulo", panel.transform, "", 17, Verde, TextAnchor.UpperLeft);
        Fijar(txtTitulo.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -10f), new Vector2(430f, 24f));

        txtEstado = Texto("Estado", panel.transform, "", 14, Tinta, TextAnchor.UpperLeft, FontStyle.Normal);
        txtEstado.horizontalOverflow = HorizontalWrapMode.Wrap;
        Fijar(txtEstado.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -36f), new Vector2(470f, 62f));

        // Botones del modo "Vías"
        grupoVias = Nodo("GrupoVias", panel.transform).gameObject;
        Fijar(grupoVias.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(240f, 50f));
        Button tipoVia = Boton("TipoVia", grupoVias.transform, spRedondeado, Verde, () => gestor.Vias.AlternarTipoVia());
        Estirar((RectTransform)tipoVia.transform, 0f);
        txtTipoVia = Texto("Texto", tipoVia.transform, "Vía simple", 18, Color.white, TextAnchor.MiddleCenter);
        Estirar(txtTipoVia.rectTransform, 0f);

        // Botones del modo "Línea"
        grupoLinea = Nodo("GrupoLinea", panel.transform).gameObject;
        Fijar(grupoLinea.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(290f, 50f));
        Button nueva = Boton("NuevaLinea", grupoLinea.transform, spRedondeado, Verde, () => gestor.CrearNuevaLinea());
        Fijar((RectTransform)nueva.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(150f, 50f));
        Etiquetar(nueva.transform, "+ Nueva línea", 16);
        Button terminar = Boton("Terminar", grupoLinea.transform, spRedondeado, Acierto, () => gestor.FinalizarComoPuntoAPunto());
        Fijar((RectTransform)terminar.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(130f, 50f));
        Etiquetar(terminar.transform, "Terminar", 16);
    }

    private void ActualizarModo()
    {
        int modo = (int)gestor.ModoActual;
        for (int i = 0; i < circulosNodos.Count; i++)
            circulosNodos[i].color = i == modo ? Verde : Tinta;

        txtTitulo.text = TitulosModo[Mathf.Clamp(modo, 0, TitulosModo.Length - 1)] + PrecioModo(gestor.ModoActual);

        string estado = gestor.TextoEstadoModo();
        txtEstado.text = estado;
        string mayus = estado.ToUpperInvariant();
        txtEstado.color = mayus.Contains("BLOQUEADO") || mayus.Contains("INSUFICIENTE") ? Rojo
            : mayus.Contains("VÁLID") ? Acierto : Tinta;

        grupoVias.SetActive(gestor.ModoActual == ModoHerramienta.ConstruirVias);
        grupoLinea.SetActive(gestor.ModoActual == ModoHerramienta.TrazarLinea);
        if (gestor.Vias != null)
            txtTipoVia.text = gestor.Vias.tipoViaSeleccionada == TipoVia.ViaDoble ? "Vía doble" : "Vía simple";
    }

    private string PrecioModo(ModoHerramienta modo)
    {
        switch (modo)
        {
            case ModoHerramienta.ConstruirEstaciones: return "   $" + gestor.CostoEstacion.ToString("N0");
            case ModoHerramienta.ConstruirCruces: return "   $" + gestor.CostoCruceX.ToString("N0");
            case ModoHerramienta.ConstruirDesvios: return "   $" + gestor.CostoDesvio.ToString("N0");
            default: return "";
        }
    }

    // =====================================================================
    //  PANEL DE LÍNEAS (arriba derecha)
    // =====================================================================

    private void ConstruirPanelLineas()
    {
        Image panel = PanelBorde("PanelLineas", raiz, Verde, Crema, 4f);
        Fijar(panel.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-20f, -20f), new Vector2(380f, 0f));
        VerticalLayoutGroup vlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(10, 10, 10, 10);
        vlg.spacing = 8f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;
        ContentSizeFitter ajuste = panel.gameObject.AddComponent<ContentSizeFitter>();
        ajuste.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // Encabezado: círculo con tren + título
        Image cabecera = Imagen("Cabecera", panel.transform, Verde, spRedondeado, true);
        cabecera.gameObject.AddComponent<LayoutElement>().preferredHeight = 64f;
        Image disco = Imagen("Disco", cabecera.transform, Crema, spCirculo, false, false);
        Fijar(disco.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(46f, 46f));
        DibujarTren(disco.transform);
        Text titulo = Texto("Titulo", cabecera.transform, "LÍNEAS", 22, Color.white, TextAnchor.MiddleLeft);
        Fijar(titulo.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(68f, 0f), new Vector2(240f, 40f));

        // Contenedor de filas
        contenedorFilas = Nodo("Filas", panel.transform);
        VerticalLayoutGroup vf = contenedorFilas.gameObject.AddComponent<VerticalLayoutGroup>();
        vf.spacing = 8f;
        vf.childControlWidth = true;
        vf.childControlHeight = true;
        vf.childForceExpandWidth = true;
        vf.childForceExpandHeight = false;
    }

    private void DibujarTren(Transform padre)
    {
        Sprite icono = Resources.Load<Sprite>("HUD/icono_tren");
        if (icono != null)
        {
            Image img = Imagen("Icono", padre, Color.white, icono, false, false);
            img.preserveAspect = true;
            Estirar(img.rectTransform, 8f);
            return;
        }

        Image cuerpo = Imagen("Cuerpo", padre, Verde, spRedondeado, true, false);
        Fijar(cuerpo.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 2f), new Vector2(22f, 26f));
        Image ventana = Imagen("Ventana", cuerpo.transform, Crema, spRedondeado, true, false);
        Fijar(ventana.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -4f), new Vector2(16f, 9f));
        for (int i = 0; i < 2; i++)
        {
            Image faro = Imagen("Faro", cuerpo.transform, Crema, spCirculo, false, false);
            Fijar(faro.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(i == 0 ? -5f : 5f, 4f), new Vector2(4f, 4f));
        }
    }

    private void ActualizarLineas()
    {
        IReadOnlyList<LineaFerroviaria> lineas = gestor.Lineas;
        int firma = lineas.Count;
        for (int i = 0; i < lineas.Count; i++)
            firma = firma * 31 + (lineas[i].cerrada ? 1 : 0);
        if (firma != firmaLineas)
        {
            firmaLineas = firma;
            ReconstruirFilas(lineas);
        }

        for (int i = 0; i < filas.Count; i++)
        {
            Fila f = filas[i];
            string info = f.linea.cerrada
                ? $"{f.linea.vagonesPorConvoy} vagones · {f.linea.trenesActivos} trenes"
                : $"{f.linea.vagonesPorConvoy} vagones · {f.linea.paradas.Count} paradas";
            if (f.info.text != info) f.info.text = info;

            string textoDespacho = gestor.TextoBotonDespacho(f.linea);
            if (f.etiquetaDespacho.text != textoDespacho)
                f.etiquetaDespacho.text = textoDespacho;
            f.botonDespacharControl.interactable = !gestor.TieneDespachoPendiente(f.linea);
        }
    }

    private void ReconstruirFilas(IReadOnlyList<LineaFerroviaria> lineas)
    {
        foreach (Transform hijo in contenedorFilas)
        {
            hijo.gameObject.SetActive(false);
            Destroy(hijo.gameObject);
        }
        filas.Clear();

        if (lineas.Count == 0)
        {
            Text vacio = Texto("SinLineas", contenedorFilas, "Aún no hay líneas.\nElige «Línea» y pulsa + Nueva línea.", 15, Tinta, TextAnchor.MiddleLeft, FontStyle.Normal);
            vacio.gameObject.AddComponent<LayoutElement>().preferredHeight = 52f;
            return;
        }

        for (int i = 0; i < lineas.Count; i++)
            filas.Add(CrearFila(i, lineas[i]));
    }

    private Fila CrearFila(int indice, LineaFerroviaria linea)
    {
        Image slot = PanelBorde("Linea_" + (indice + 1), contenedorFilas, Verde, Crema, 3f);
        slot.gameObject.AddComponent<LayoutElement>().preferredHeight = 72f;
        Fila fila = new Fila { linea = linea };

        Image muestra = Imagen("Color", slot.transform, linea.colorLinea, spCirculo, false, false);
        Fijar(muestra.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(24f, 24f));

        fila.nombre = Texto("Nombre", slot.transform, linea.nombre, 19, Tinta, TextAnchor.UpperLeft);
        Fijar(fila.nombre.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(50f, -10f), new Vector2(170f, 26f));
        fila.info = Texto("Info", slot.transform, "", 14, Verde, TextAnchor.LowerLeft, FontStyle.Normal);
        Fijar(fila.info.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(50f, 10f), new Vector2(190f, 22f));

        int idx = indice;

        // Mientras la línea se está trazando: ajustar vagones
        fila.botonesAbierta = Nodo("Vagones", slot.transform).gameObject;
        Fijar(fila.botonesAbierta.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(90f, 38f));
        Button menos = Boton("Menos", fila.botonesAbierta.transform, spRedondeado, Verde, () => gestor.CambiarVagones(idx, -1));
        Fijar((RectTransform)menos.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(40f, 38f));
        Etiquetar(menos.transform, "-", 22);
        Button mas = Boton("Mas", fila.botonesAbierta.transform, spRedondeado, Verde, () => gestor.CambiarVagones(idx, 1));
        Fijar((RectTransform)mas.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(40f, 38f));
        Etiquetar(mas.transform, "+", 22);

        // Línea ya cerrada: despachar tren
        fila.botonDespachar = Nodo("Despachar", slot.transform).gameObject;
        Fijar(fila.botonDespachar.GetComponent<RectTransform>(), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(110f, 38f));
        Button despachar = Boton("Boton", fila.botonDespachar.transform, spRedondeado, Acierto, () => gestor.DespacharTren(idx));
        Estirar((RectTransform)despachar.transform, 0f);
        Etiquetar(despachar.transform, "Despachar", 15);
        fila.botonDespacharControl = despachar;
        fila.etiquetaDespacho = despachar.GetComponentInChildren<Text>();

        fila.botonesAbierta.SetActive(!linea.cerrada);
        fila.botonDespachar.SetActive(linea.cerrada);
        return fila;
    }

    // =====================================================================
    //  FÁBRICAS DE ELEMENTOS
    // =====================================================================

    private RectTransform Nodo(string nombre, Transform padre)
    {
        GameObject go = new GameObject(nombre, typeof(RectTransform));
        go.transform.SetParent(padre, false);
        return go.GetComponent<RectTransform>();
    }

    private Image Imagen(string nombre, Transform padre, Color color, Sprite sprite, bool segmentada, bool bloqueaClics = true)
    {
        RectTransform rt = Nodo(nombre, padre);
        Image img = rt.gameObject.AddComponent<Image>();
        img.sprite = sprite;
        img.type = segmentada ? Image.Type.Sliced : Image.Type.Simple;
        img.color = color;
        img.raycastTarget = bloqueaClics;
        return img;
    }

    /// <summary>Marco de color + relleno interior (borde = grosor). Los hijos se añaden al marco.</summary>
    private Image PanelBorde(string nombre, Transform padre, Color borde, Color relleno, float grosor)
    {
        Image exterior = Imagen(nombre, padre, borde, spRedondeado, true);
        Image interior = Imagen("Relleno", exterior.transform, relleno, spRedondeado, true, false);
        Estirar(interior.rectTransform, grosor);
        interior.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        return exterior;
    }

    private Text Texto(string nombre, Transform padre, string contenido, int tam, Color color,
        TextAnchor ancla, FontStyle estilo = FontStyle.Bold)
    {
        RectTransform rt = Nodo(nombre, padre);
        Text t = rt.gameObject.AddComponent<Text>();
        t.font = fuente;
        t.text = contenido;
        t.fontSize = tam;
        t.color = color;
        t.alignment = ancla;
        t.fontStyle = estilo;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        return t;
    }

    private void Etiquetar(Transform boton, string texto, int tam)
    {
        Text t = Texto("Texto", boton, texto, tam, Color.white, TextAnchor.MiddleCenter);
        Estirar(t.rectTransform, 0f);
    }

    private Button Boton(string nombre, Transform padre, Sprite sprite, Color color, UnityAction alClic)
    {
        Image img = Imagen(nombre, padre, color, sprite, sprite == spRedondeado);
        Button b = img.gameObject.AddComponent<Button>();
        b.targetGraphic = img;
        ColorBlock cb = b.colors;
        cb.normalColor = Color.white;
        cb.highlightedColor = new Color(0.88f, 0.88f, 0.88f);
        cb.pressedColor = new Color(0.7f, 0.7f, 0.7f);
        cb.selectedColor = Color.white;
        cb.colorMultiplier = 1f;
        b.colors = cb;
        b.onClick.AddListener(alClic);
        return b;
    }

    private static void Fijar(RectTransform rt, Vector2 ancla, Vector2 pivote, Vector2 posicion, Vector2 tam)
    {
        rt.anchorMin = ancla;
        rt.anchorMax = ancla;
        rt.pivot = pivote;
        rt.anchoredPosition = posicion;
        rt.sizeDelta = tam;
    }

    private static void Estirar(RectTransform rt, float margen)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(margen, margen);
        rt.offsetMax = new Vector2(-margen, -margen);
    }

    /// <summary>Rectángulo redondeado (o círculo) generado por código; con bordes para 9-slice.</summary>
    private static Sprite CrearRedondeado(int tam, int radio, bool conBordes)
    {
        Texture2D tex = new Texture2D(tam, tam, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        Color32[] px = new Color32[tam * tam];
        for (int y = 0; y < tam; y++)
        {
            for (int x = 0; x < tam; x++)
            {
                float cx = Mathf.Clamp(x + 0.5f, radio, tam - radio);
                float cy = Mathf.Clamp(y + 0.5f, radio, tam - radio);
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(cx, cy));
                byte a = (byte)(Mathf.Clamp01(radio - d + 0.5f) * 255f);
                px[y * tam + x] = new Color32(255, 255, 255, a);
            }
        }
        tex.SetPixels32(px);
        tex.Apply();
        Vector4 borde = conBordes ? new Vector4(radio, radio, radio, radio) : Vector4.zero;
        return Sprite.Create(tex, new Rect(0, 0, tam, tam), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, borde);
    }
}

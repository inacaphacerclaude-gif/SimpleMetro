using System.Collections.Generic;
using UnityEngine;

public class ConstructorVias : MonoBehaviour
{
    [Header("Tipo de Vía a Construir")]
    public TipoVia tipoViaSeleccionada = TipoVia.ViaSimple;

    [Header("Parámetros de Ingeniería Ferroviaria")]
    public float radioMinimoCurva = ConfiguracionEscala.RadioMinimoCurvaVia;
    public float longitudMinimaTramo = 4f;
    public int resolucionCurva = 28;
    public float anchoComprobacionVia = 1.4f;

    [Header("Economía y Visual")]
    public float costoPorMetroSimple = 150f;
    public float costoPorMetroDoble = 280f;
    public Color colorRielConstruido = new Color(0.22f, 0.22f, 0.25f);
    public Color colorPreviewValido = new Color(0.1f, 0.9f, 0.2f, 0.85f);
    public Color colorPreviewInvalido = new Color(0.95f, 0.15f, 0.15f, 0.85f);

    [Header("Modelos 3D de Vía y Catenaria")]
    [SerializeField] private GameObject prefabSegmentoVia;
    [SerializeField] private GameObject prefabPosteCatenaria;
    [SerializeField] private Material materialCableCatenaria;
    [SerializeField] private float grosorCableCatenaria = 0.025f;
    [SerializeField] private float largoPrefabSegmentoVia = 10f;
    [SerializeField] private float separacionPostesCatenaria = 25f;
    [SerializeField] private float alturaCableCatenaria = 4.5f;

    public List<TramoVia> todosLosTramos = new List<TramoVia>();

    private bool construyendo = false;
    private Vector3 puntoAncla;
    private Vector3 tangenteAncla;
    private Vector3 controlP0Preview;
    private Vector3 controlP1Preview;
    private Vector3 controlP2Preview;
    private Vector3 controlP3Preview;
    private bool tieneTangentePrevia = false;
    private TramoVia tramoAnclaOrigen;
    private bool ancladoEnFinDeTramo = true;

    private LineRenderer previewLR;
    private List<Vector3> puntosPreviewActual = new List<Vector3>();
    private Vector3 tangenteFinPreview;
    private bool tramoActualEsValido = false;
    private string motivoInvalidez = "";
    private float longitudPreviewActual;
    private const float LongitudMaximaTramo = 3000f;

    private TramoVia tramoSnapDestino;
    private bool snapEnInicioDestino = true;

    public bool EstaConstruyendo => construyendo;
    public bool TramoActualEsValido => tramoActualEsValido;
    public float LongitudPreviewActual => longitudPreviewActual;

    void Awake()
    {
        GameObject objPrev = new GameObject("PreviewVia");
        objPrev.transform.SetParent(transform);
        previewLR = objPrev.AddComponent<LineRenderer>();
        previewLR.startWidth = 0.5f;
        previewLR.endWidth = 0.5f;
        previewLR.material = new Material(Shader.Find("Sprites/Default"));
        previewLR.enabled = false;

        if (prefabSegmentoVia == null)
            Debug.LogWarning("No hay prefabSegmentoVia asignado; se usarán LineRenderers como respaldo visual.");
    }

    public void AlternarTipoVia()
    {
        tipoViaSeleccionada = tipoViaSeleccionada == TipoVia.ViaSimple ? TipoVia.ViaDoble : TipoVia.ViaSimple;
    }

    public void ActualizarPreview(Vector3 puntoCursorSuelo, float presupuestoActual)
    {
        if (!construyendo)
        {
            previewLR.enabled = false;
            longitudPreviewActual = 0f;
            tramoActualEsValido = false;
            return;
        }

        Vector3 destino = new Vector3(puntoCursorSuelo.x, ConfiguracionEscala.AlturaRielSobreSuelo, puntoCursorSuelo.z);
        destino = AplicarSnapExtremos(destino, out Vector3 tangenteObjetivo, out bool hizoSnapDestino, out tramoSnapDestino, out snapEnInicioDestino);

        Vector3 vectorCuerda = destino - puntoAncla;
        float distancia = vectorCuerda.magnitude;

        if (distancia < 0.5f)
        {
            previewLR.enabled = false;
            longitudPreviewActual = distancia;
            tramoActualEsValido = false;
            motivoInvalidez = "";
            return;
        }

        previewLR.enabled = true;
        previewLR.startWidth = tipoViaSeleccionada == TipoVia.ViaDoble ? 1.1f : 0.5f;
        previewLR.endWidth = previewLR.startWidth;
        puntosPreviewActual.Clear();

        // 1. Tangente de salida (P0 -> P1)
        Vector3 dirSalida = tieneTangentePrevia ? tangenteAncla.normalized : vectorCuerda.normalized;

        // 2. Tangente de llegada (P2 -> P3): si hace snap con una vía existente, debe entrar alineado con ella
        Vector3 dirLlegada = hizoSnapDestino
            ? tangenteObjetivo.normalized
            : (tieneTangentePrevia ? Vector3.Reflect(-dirSalida, Vector3.Cross(Vector3.up, vectorCuerda.normalized)).normalized : vectorCuerda.normalized);

        if (!hizoSnapDestino && !tieneTangentePrevia)
            dirLlegada = vectorCuerda.normalized;
        else if (!hizoSnapDestino)
            dirLlegada = (2f * vectorCuerda.normalized - dirSalida).normalized;

        // 3. Curva Bézier Cúbica (P0, P1, P2, P3) para garantizar empalmes tangenciales suaves en ambos extremos
        float factorControl = distancia * 0.4f;
        Vector3 p0 = puntoAncla;
        Vector3 p1 = p0 + dirSalida * factorControl;
        Vector3 p3 = destino;
        Vector3 p2 = p3 - dirLlegada * factorControl;
        controlP0Preview = p0;
        controlP1Preview = p1;
        controlP2Preview = p2;
        controlP3Preview = p3;

        int segmentosCurva = Mathf.Max(
            Mathf.Max(23, resolucionCurva),
            TramoVia.ObtenerResolucionMuestreo(p0, p1, p2, p3));

        for (int i = 0; i <= segmentosCurva; i++)
        {
            float t = i / (float)segmentosCurva;
            Vector3 punto = CalcularPuntoBezierCubico(p0, p1, p2, p3, t);
            punto.y = ConfiguracionEscala.AlturaRielSobreSuelo;
            puntosPreviewActual.Add(punto);
        }

        longitudPreviewActual = CalcularLongitudPuntos(puntosPreviewActual);
        tangenteFinPreview = (puntosPreviewActual[puntosPreviewActual.Count - 1] - puntosPreviewActual[puntosPreviewActual.Count - 2]).normalized;

        // 4. Validar curvatura tanto en la salida como en el empalme de llegada
        tramoActualEsValido = ValidarCurva(
            distancia, dirSalida, dirLlegada, vectorCuerda.normalized, hizoSnapDestino,
            presupuestoActual, p0, p1, p2, p3, out motivoInvalidez);

        Color colorAplicar = tramoActualEsValido ? colorPreviewValido : colorPreviewInvalido;
        previewLR.positionCount = puntosPreviewActual.Count;
        previewLR.SetPositions(puntosPreviewActual.ToArray());
        previewLR.startColor = colorAplicar;
        previewLR.endColor = colorAplicar;
    }

    private bool ValidarCurva(
        float distancia,
        Vector3 dirSalida,
        Vector3 dirLlegada,
        Vector3 dirCuerda,
        bool hizoSnapDestino,
        float presupuesto,
        Vector3 p0,
        Vector3 p1,
        Vector3 p2,
        Vector3 p3,
        out string motivo)
    {
        if (distancia < longitudMinimaTramo) { motivo = "Tramo demasiado corto"; return false; }
        if (longitudPreviewActual > LongitudMaximaTramo)
        {
            motivo = $"Tramo demasiado largo ({longitudPreviewActual:F1}m > {LongitudMaximaTramo:F0}m)";
            return false;
        }

        // Validar ángulo de salida
        float anguloSalida = Vector3.Angle(dirSalida, dirCuerda);
        if (anguloSalida > 80f) { motivo = $"Curva de salida muy cerrada ({anguloSalida:F0}°)"; return false; }

        // Validar ángulo de empalme al cerrar círculo o conectar con otra vía
        if (hizoSnapDestino)
        {
            float anguloEmpalme = Vector3.Angle(dirCuerda, dirLlegada);
            float anguloTotalGiro = Vector3.Angle(dirSalida, dirLlegada);

            if (anguloEmpalme > 80f || anguloTotalGiro > 135f)
            {
                motivo = $"Ángulo de cierre inválido ({Mathf.Max(anguloEmpalme, anguloTotalGiro):F0}°)";
                return false;
            }
        }

        // Calcular radio mínimo real a lo largo de los segmentos muestreados de la curva
        float radioMinimoDetectado = TramoVia.CalcularRadioCurvaturaMinimo(p0, p1, p2, p3);
        float radioMinimoRequerido = Mathf.Max(radioMinimoCurva, ConfiguracionEscala.RadioMinimoCurvaVia);
        if (radioMinimoDetectado < radioMinimoRequerido)
        {
            motivo = $"Radio muy cerrado ({radioMinimoDetectado:F1}m < {radioMinimoRequerido:F1}m)";
            return false;
        }

        float tarifa = tipoViaSeleccionada == TipoVia.ViaDoble ? costoPorMetroDoble : costoPorMetroSimple;
        float costo = CalcularLongitudPuntos(puntosPreviewActual) * tarifa;
        if (presupuesto < costo) { motivo = $"Presupuesto insuficiente (${costo:N0})"; return false; }

        for (int i = 2; i < puntosPreviewActual.Count - 2; i++)
        {
            Vector3 p = puntosPreviewActual[i];
            foreach (var tramoExistente in todosLosTramos)
            {
                foreach (var pExistente in tramoExistente.puntosCurva)
                {
                    float dx = p.x - pExistente.x;
                    float dz = p.z - pExistente.z;
                    if (dx * dx + dz * dz < anchoComprobacionVia * anchoComprobacionVia)
                    {
                        motivo = "Superposición con vía existente";
                        return false;
                    }
                }
            }
        }

        motivo = "";
        return true;
    }

    public void IntentarClickConstruccion(Vector3 puntoCursorSuelo, ref float presupuesto)
    {
        Vector3 puntoSuelo = new Vector3(puntoCursorSuelo.x, ConfiguracionEscala.AlturaRielSobreSuelo, puntoCursorSuelo.z);

        if (!construyendo)
        {
            puntoAncla = AplicarSnapExtremos(puntoSuelo, out Vector3 tangSnap, out bool hizoSnap, out tramoAnclaOrigen, out bool snapEnInicio);
            ancladoEnFinDeTramo = !snapEnInicio;
            tieneTangentePrevia = hizoSnap;
            tangenteAncla = tangSnap;
            construyendo = true;
            return;
        }

        if (!tramoActualEsValido)
        {
            Debug.LogWarning($"Bloqueado: {motivoInvalidez}");
            return;
        }

        float tarifa = tipoViaSeleccionada == TipoVia.ViaDoble ? costoPorMetroDoble : costoPorMetroSimple;
        presupuesto -= CalcularLongitudPuntos(puntosPreviewActual) * tarifa;

        GameObject objTramo = new GameObject($"Tramo_{tipoViaSeleccionada}_{todosLosTramos.Count + 1}");
        objTramo.transform.SetParent(transform);
        TramoVia nuevoTramo = objTramo.AddComponent<TramoVia>();
        nuevoTramo.ConfigurarRecursosVisuales(
            prefabSegmentoVia,
            prefabPosteCatenaria,
            materialCableCatenaria,
            grosorCableCatenaria,
            largoPrefabSegmentoVia,
            separacionPostesCatenaria,
            alturaCableCatenaria);
        Vector3 tangIni = (puntosPreviewActual[1] - puntosPreviewActual[0]).normalized;
        nuevoTramo.Inicializar(
            puntosPreviewActual, tangIni, tangenteFinPreview, colorRielConstruido, tipoViaSeleccionada,
            controlP0Preview, controlP1Preview, controlP2Preview, controlP3Preview);
        todosLosTramos.Add(nuevoTramo);

        if (tramoAnclaOrigen != null)
        {
            nuevoTramo.tramosConectadosInicio.Add(tramoAnclaOrigen);
            if (ancladoEnFinDeTramo) tramoAnclaOrigen.tramosConectadosFin.Add(nuevoTramo);
            else tramoAnclaOrigen.tramosConectadosInicio.Add(nuevoTramo);
        }
        if (tramoSnapDestino != null)
        {
            nuevoTramo.tramosConectadosFin.Add(tramoSnapDestino);
            if (snapEnInicioDestino) tramoSnapDestino.tramosConectadosInicio.Add(nuevoTramo);
            else tramoSnapDestino.tramosConectadosFin.Add(nuevoTramo);
        }

        // Si cerró contra una vía existente, soltar automáticamente el trazado
        if (tramoSnapDestino != null)
        {
            CancelarConstruccion();
            return;
        }

        puntoAncla = puntosPreviewActual[puntosPreviewActual.Count - 1];
        tangenteAncla = tangenteFinPreview;
        tieneTangentePrevia = true;
        tramoAnclaOrigen = nuevoTramo;
        ancladoEnFinDeTramo = true;
    }

    // Devuelve la dirección de flujo con la que debe entrar un tramo nuevo al engancharse en el inicio o fin
    private Vector3 AplicarSnapExtremos(Vector3 pos, out Vector3 tangenteFlujo, out bool snapRealizado, out TramoVia tramoTocado, out bool enInicio)
    {
        tangenteFlujo = Vector3.forward;
        snapRealizado = false;
        tramoTocado = null;
        enInicio = true;
        float radioSnap = 2.0f;

        foreach (var tramo in todosLosTramos)
        {
            Vector3 inicio = tramo.puntosCurva[0];
            Vector3 fin = tramo.puntosCurva[tramo.puntosCurva.Count - 1];

            // Si te conectas al INICIO del primer tramo (ej. cerrando un círculo), debes entrar siguiendo su tangenteInicio
            if (DistanciaHorizontal(pos, inicio) < radioSnap)
            {
                tangenteFlujo = tramo.tangenteInicio;
                snapRealizado = true;
                tramoTocado = tramo;
                enInicio = true;
                return inicio;
            }

            // Si te conectas al FIN de un tramo existente, sales siguiendo su tangenteFin
            if (DistanciaHorizontal(pos, fin) < radioSnap)
            {
                tangenteFlujo = tramo.tangenteFin;
                snapRealizado = true;
                tramoTocado = tramo;
                enInicio = false;
                return fin;
            }
        }
        return pos;
    }

    private static float DistanciaHorizontal(Vector3 a, Vector3 b)
    {
        return Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
    }

    private Vector3 CalcularPuntoBezierCubico(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float u = 1f - t;
        float tt = t * t;
        float uu = u * u;
        float uuu = uu * u;
        float ttt = tt * t;

        return (uuu * p0) + (3f * uu * t * p1) + (3f * u * tt * p2) + (ttt * p3);
    }

    private float CalcularLongitudPuntos(List<Vector3> pts)
    {
        float total = 0f;
        for (int i = 0; i < pts.Count - 1; i++)
            total += Vector3.Distance(pts[i], pts[i + 1]);
        return total;
    }

    public void CancelarConstruccion()
    {
        construyendo = false;
        tieneTangentePrevia = false;
        tramoAnclaOrigen = null;
        longitudPreviewActual = 0f;
        tramoActualEsValido = false;
        previewLR.enabled = false;
    }

    public string ObtenerEstadoTexto()
    {
        string tipoTxt = tipoViaSeleccionada == TipoVia.ViaDoble ? "VÍA DOBLE (Ida/Vuelta)" : "VÍA SIMPLE (1 Sentido)";
        if (!construyendo) return $"[{tipoTxt}] Clic en mapa para iniciar vía";
        if (longitudPreviewActual < 0.5f) return $"[{tipoTxt}] Extiende el tramo";
        return tramoActualEsValido ? $"[{tipoTxt}] VÍA VÁLIDA" : $"BLOQUEADO: {motivoInvalidez}";
    }
}
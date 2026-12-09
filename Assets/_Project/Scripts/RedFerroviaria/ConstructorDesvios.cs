using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(ConstructorVias))]
public class ConstructorDesvios : MonoBehaviour
{
    [Header("Configuración del Desvío")]
    [SerializeField] private float costoDesvio = 500f;
    [SerializeField] private float radioEngancheVia = 6f;
    [SerializeField] private float largoDesvio = 10f;
    [SerializeField] private float anguloDesvio = 15f;
    [SerializeField] private float velocidadMaximaDesvioMs = 11.1f;
    [SerializeField] private GestorRedBloques gestorRedBloques;

    private ConstructorVias constructorVias;
    private LineRenderer previewLR;
    private TramoVia tramoDetectado;
    private Vector3 puntoEnganche;
    private Quaternion rotacionEnganche;
    private bool carrilVueltaSeleccionado;
    private bool posicionValida;
    private string motivoInvalidez = "Acerca el cursor a una vía.";
    private bool esIzquierda;

    private readonly List<Vector3> puntosPreview = new List<Vector3>();
    private Vector3 controlP0;
    private Vector3 controlP1;
    private Vector3 controlP2;
    private Vector3 controlP3;

    public float CostoDesvio => costoDesvio;

    private void Awake()
    {
        ResolverReferencias();

        GameObject objPreview = new GameObject("Preview_Desvio");
        objPreview.transform.SetParent(transform);
        previewLR = objPreview.AddComponent<LineRenderer>();
        previewLR.useWorldSpace = true;
        previewLR.startWidth = 0.4f;
        previewLR.endWidth = 0.4f;
        previewLR.sharedMaterial = TramoVia.MaterialLineaCompartido;
        previewLR.enabled = false;
    }

    private void OnEnable()
    {
        ResolverReferencias();
    }

    private void ResolverReferencias()
    {
        if (constructorVias == null)
            constructorVias = GetComponent<ConstructorVias>();
        if (gestorRedBloques == null && constructorVias != null)
            gestorRedBloques = constructorVias.GestorRedBloquesActual;
        if (gestorRedBloques == null)
            gestorRedBloques = GetComponentInParent<GestorRedBloques>();
        if (gestorRedBloques == null)
            gestorRedBloques = FindFirstObjectByType<GestorRedBloques>();
    }

    public void ActualizarPreview(Vector3 cursor, float presupuesto)
    {
        tramoDetectado = null;
        carrilVueltaSeleccionado = false;
        posicionValida = false;
        float mejorDistancia = float.MaxValue;

        if (constructorVias == null || previewLR == null)
        {
            motivoInvalidez = "No se encontró ConstructorVias o LineRenderer de preview.";
            OcultarPreview();
            return;
        }

        foreach (TramoVia tramo in constructorVias.todosLosTramos)
        {
            if (tramo == null)
                continue;

            BuscarEnCarril(tramo, tramo.puntosCarrilIda, false, cursor, ref mejorDistancia);
            if (tramo.tipoVia == TipoVia.ViaDoble)
                BuscarEnCarril(tramo, tramo.puntosCarrilVuelta, true, cursor, ref mejorDistancia);
        }

        if (tramoDetectado == null)
        {
            motivoInvalidez = "Acerca el cursor a una vía.";
            OcultarPreview();
            return;
        }

        CalcularCurvaDesvio();

        float costoTotal = CostoDesvio;
        posicionValida = presupuesto >= costoTotal;
        motivoInvalidez = posicionValida
            ? "Desvío válido. Haz clic para construir."
            : "Presupuesto insuficiente.";

        Color color = posicionValida
            ? new Color(0.1f, 0.9f, 0.2f, 0.85f)
            : new Color(0.95f, 0.15f, 0.15f, 0.85f);
        previewLR.positionCount = puntosPreview.Count;
        previewLR.SetPositions(puntosPreview.ToArray());
        previewLR.startColor = color;
        previewLR.endColor = color;
        previewLR.enabled = true;
    }

    private void BuscarEnCarril(
        TramoVia tramo,
        List<Vector3> puntos,
        bool carrilVuelta,
        Vector3 cursor,
        ref float mejorDistancia)
    {
        if (puntos == null || puntos.Count < 2)
            return;

        Vector2 cursorPlano = new Vector2(cursor.x, cursor.z);
        for (int i = 0; i < puntos.Count - 1; i++)
        {
            Vector3 inicio = puntos[i];
            Vector3 fin = puntos[i + 1];
            Vector2 inicioPlano = new Vector2(inicio.x, inicio.z);
            Vector2 vectorPlano = new Vector2(fin.x - inicio.x, fin.z - inicio.z);
            float largoCuadrado = vectorPlano.sqrMagnitude;
            if (largoCuadrado < 0.0001f)
                continue;

            float proporcion = Mathf.Clamp01(Vector2.Dot(cursorPlano - inicioPlano, vectorPlano) / largoCuadrado);
            Vector3 puntoCercano = Vector3.Lerp(inicio, fin, proporcion);
            float distancia = DistanciaHorizontal(cursor, puntoCercano);
            if (distancia >= radioEngancheVia || distancia >= mejorDistancia)
                continue;

            Vector3 direccion = (fin - inicio).normalized;
            if (direccion.sqrMagnitude < 0.0001f)
                continue;

            mejorDistancia = distancia;
            tramoDetectado = tramo;
            carrilVueltaSeleccionado = carrilVuelta;
            puntoEnganche = puntoCercano;
            rotacionEnganche = Quaternion.LookRotation(carrilVuelta ? -direccion : direccion);
        }
    }

    private void CalcularCurvaDesvio()
    {
        puntosPreview.Clear();

        controlP0 = puntoEnganche;
        Vector3 direccionAdelante = rotacionEnganche * Vector3.forward;
        Vector3 direccionDerecha = rotacionEnganche * Vector3.right;
        float lado = esIzquierda ? -1f : 1f;

        float desplazamientoLateral = largoDesvio * Mathf.Sin(anguloDesvio * Mathf.Deg2Rad);
        float avanceFrontal = largoDesvio * Mathf.Cos(anguloDesvio * Mathf.Deg2Rad);
        controlP3 = controlP0 +
            direccionAdelante * avanceFrontal +
            direccionDerecha * desplazamientoLateral * lado;
        controlP1 = controlP0 + direccionAdelante * (largoDesvio * 0.4f);
        controlP2 = controlP3 - direccionAdelante * (largoDesvio * 0.2f);

        const int segmentos = 20;
        for (int i = 0; i <= segmentos; i++)
        {
            float t = i / (float)segmentos;
            puntosPreview.Add(CalcularPuntoBezier(controlP0, controlP1, controlP2, controlP3, t));
        }
    }

    public string ObtenerEstadoTexto() => motivoInvalidez;

    public void OcultarPreview()
    {
        if (previewLR != null)
            previewLR.enabled = false;
    }

    public void AlternarLado()
    {
        esIzquierda = !esIzquierda;
    }

    public void IntentarConstruir(ref float presupuesto)
    {
        ResolverReferencias();
        float costoTotal = CostoDesvio;
        if (!posicionValida || tramoDetectado == null || puntosPreview.Count < 2 ||
            constructorVias == null || gestorRedBloques == null || presupuesto < costoTotal ||
            tramoDetectado.puntosCurva == null || tramoDetectado.puntosCurva.Count < 2)
            return;

        GameObject objetoDesvio = new GameObject($"Desvio_{(esIzquierda ? "Izq" : "Der")}_{tramoDetectado.name}");
        objetoDesvio.transform.SetParent(transform);
        DesvioVia desvio = objetoDesvio.AddComponent<DesvioVia>();

        GameObject objetoRamal = new GameObject($"Ramal_{objetoDesvio.name}");
        objetoRamal.transform.SetParent(objetoDesvio.transform);
        TramoVia tramoRamal = objetoRamal.AddComponent<TramoVia>();
        constructorVias.ConfigurarRecursosVisuales(tramoRamal);

        Vector3 tangenteInicio = (puntosPreview[1] - puntosPreview[0]).normalized;
        Vector3 tangenteFin = (puntosPreview[puntosPreview.Count - 1] -
            puntosPreview[puntosPreview.Count - 2]).normalized;
        tramoRamal.Inicializar(
            puntosPreview,
            tangenteInicio,
            tangenteFin,
            constructorVias.colorRielConstruido,
            TipoVia.ViaSimple,
            controlP0,
            controlP1,
            controlP2,
            controlP3);
        constructorVias.LimpiarPostesSobreVias(tramoRamal);

        if (!desvio.ConfigurarDesvio(
                tramoDetectado, puntoEnganche, tramoRamal, constructorVias, carrilVueltaSeleccionado))
        {
            Destroy(objetoDesvio);
            return;
        }

        if (!constructorVias.RegistrarDesvioEnRed(
                tramoDetectado,
                carrilVueltaSeleccionado,
                tramoRamal,
                puntoEnganche,
                velocidadMaximaDesvioMs))
        {
            constructorVias.todosLosTramos.Remove(tramoRamal);
            constructorVias.todosLosDesvios.Remove(desvio);
            Destroy(objetoDesvio);
            return;
        }

        presupuesto -= costoTotal;
        OcultarPreview();
        Debug.Log("Desvío creado como unión virtual; la vía original permanece intacta.");
    }

    private Vector3 CalcularPuntoBezier(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float u = 1f - t;
        return (u * u * u * p0) +
            (3f * u * u * t * p1) +
            (3f * u * t * t * p2) +
            (t * t * t * p3);
    }

    private static float DistanciaHorizontal(Vector3 a, Vector3 b)
    {
        return Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
    }
}

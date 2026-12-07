using System.Collections.Generic;
using UnityEngine;

public class ConstructorEstaciones : MonoBehaviour
{
    [Header("Configuración de Estación")]
    public float costoEstacion = 25000f;
    public float radioEngancheVia = 4.0f;

    public List<Estacion> todasLasEstaciones = new List<Estacion>();

    private GameObject previewEstacion;
    private Renderer[] previewRenderers;
    private bool posicionValida = false;
    private TramoVia tramoDetectado;
    private Vector3 posEnganche;
    private Quaternion rotEnganche;
    private TramoVia tramoPreviewMalla;
    private Vector3 centroPreviewMalla;
    private float desplazamientoPreviewMalla = float.NaN;
    private ConstructorCruces constructorCruces;

    void Awake()
    {
        constructorCruces = GetComponent<ConstructorCruces>();
        previewEstacion = new GameObject("PreviewEstacion");
        previewEstacion.name = "PreviewEstacion";
        previewEstacion.transform.SetParent(transform);
        previewRenderers = new Renderer[2];
        previewRenderers[0] = CrearPlataformaVisual(
            previewEstacion.transform,
            "Preview_Anden_Lateral_1");
        previewRenderers[1] = CrearPlataformaVisual(
            previewEstacion.transform,
            "Preview_Anden_Lateral_2");
        previewEstacion.SetActive(false);
    }

    public void ActualizarPreview(Vector3 posCursorSuelo, ConstructorVias constructorVias, float presupuesto)
    {
        tramoDetectado = null;

        foreach (var tramo in constructorVias.todosLosTramos)
        {
            if (tramo.ObtenerPuntoMasCercano(posCursorSuelo, radioEngancheVia, out Vector3 pExacto, out Vector3 dirRiel))
            {
                tramoDetectado = tramo;
                posEnganche = pExacto;
                rotEnganche = Quaternion.LookRotation(dirRiel);
                break;
            }
        }

        if (tramoDetectado == null)
        {
            previewEstacion.SetActive(false);
            posicionValida = false;
            return;
        }

        previewEstacion.SetActive(true);
        previewEstacion.transform.position = posEnganche;
        previewEstacion.transform.rotation = rotEnganche;
        float desplazamientoLateral = ObtenerDesplazamientoLateral(tramoDetectado.tipoVia);
        if (tramoPreviewMalla != tramoDetectado ||
            (centroPreviewMalla - posEnganche).sqrMagnitude > 0.0001f ||
            !Mathf.Approximately(desplazamientoPreviewMalla, desplazamientoLateral))
        {
            ActualizarMallaPlataforma(previewRenderers[0], tramoDetectado, posEnganche, desplazamientoLateral, -1);
            ActualizarMallaPlataforma(previewRenderers[1], tramoDetectado, posEnganche, desplazamientoLateral, 1);
            tramoPreviewMalla = tramoDetectado;
            centroPreviewMalla = posEnganche;
            desplazamientoPreviewMalla = desplazamientoLateral;
        }

        bool sinEstacionPrevia = tramoDetectado.estacionEnTramo == null;
        bool dineroSuficiente = presupuesto >= costoEstacion;

        bool curvaturaValida =
            tramoDetectado.ObtenerRadioEnPunto(posEnganche) >= ConfiguracionEscala.RadioMinimoCurvaEstacion;
        float separacionCruce = ConfiguracionEscala.LargoEstacion * 0.5f +
            (ConfiguracionEscala.DistanciaInicioAgujas - ConfiguracionEscala.DistanciaBordeAgujas) * 0.5f;
        bool sinCruceEnAnden = constructorCruces == null ||
            !constructorCruces.HayCruceEnRadio(posEnganche, separacionCruce);
        posicionValida = sinEstacionPrevia && dineroSuficiente && curvaturaValida &&
                         sinCruceEnAnden;
        Color col = posicionValida ? new Color(0.1f, 0.9f, 0.2f, 0.6f) : new Color(0.95f, 0.15f, 0.15f, 0.6f);
        foreach (Renderer previewRenderer in previewRenderers)
        {
            previewRenderer.material.color = col;
            if (previewRenderer.material.HasProperty("_BaseColor"))
                previewRenderer.material.SetColor("_BaseColor", col);
        }
    }

    public void IntentarConstruirEstacion(ref float presupuesto)
    {
        if (!posicionValida || tramoDetectado == null) return;

        presupuesto -= costoEstacion;

        GameObject objEst = new GameObject($"Estacion_{todasLasEstaciones.Count + 1}");
        objEst.transform.position = posEnganche;
        objEst.transform.rotation = rotEnganche;

        float desplazamientoLateral = ObtenerDesplazamientoLateral(tramoDetectado.tipoVia);
        Renderer anden1 = CrearPlataformaVisual(objEst.transform, "Anden_Lateral_1");
        Renderer anden2 = CrearPlataformaVisual(objEst.transform, "Anden_Lateral_2");
        ActualizarMallaPlataforma(anden1, tramoDetectado, posEnganche, desplazamientoLateral, -1);
        ActualizarMallaPlataforma(anden2, tramoDetectado, posEnganche, desplazamientoLateral, 1);

        Estacion est = objEst.AddComponent<Estacion>();
        est.nombreEstacion = $"Estación {todasLasEstaciones.Count + 1}";
        est.tramoAsociado = tramoDetectado;
        tramoDetectado.estacionEnTramo = est;
        todasLasEstaciones.Add(est);

        Debug.Log($"Construida {est.nombreEstacion} con 2 andenes visibles.");
    }

    private float ObtenerDesplazamientoLateral(TipoVia tipoVia)
    {
        return tipoVia == TipoVia.ViaDoble
            ? ConfiguracionEscala.DesplazamientoLateralPlataforma
            : ConfiguracionEscala.DesplazamientoLateralPlataformaViaSimple;
    }

    private Renderer CrearPlataformaVisual(Transform padre, string nombre)
    {
        GameObject plat = GameObject.CreatePrimitive(PrimitiveType.Cube);
        plat.name = nombre;
        plat.transform.SetParent(padre);
        plat.transform.localPosition = Vector3.zero;
        plat.transform.localRotation = Quaternion.identity;
        plat.transform.localScale = Vector3.one;
        Destroy(plat.GetComponent<Collider>());
        plat.GetComponent<MeshFilter>().sharedMesh = new Mesh { name = $"{nombre}_MallaCurva" };
        return plat.GetComponent<Renderer>();
    }

    private void ActualizarMallaPlataforma(
        Renderer plataforma,
        TramoVia tramo,
        Vector3 centroEstacion,
        float desplazamientoLateral,
        int lado)
    {
        List<Vector3> puntos = tramo.puntosCentro;
        if (puntos == null || puntos.Count < 2)
        {
            Debug.LogError($"No se pudo construir el andén curvo de {tramo.name}: la vía no tiene puntos suficientes.");
            return;
        }

        List<float> distancias = new List<float>(puntos.Count) { 0f };
        for (int i = 1; i < puntos.Count; i++)
            distancias.Add(distancias[i - 1] + DistanciaHorizontal(puntos[i - 1], puntos[i]));
        if (distancias[distancias.Count - 1] <= 0.0001f)
        {
            Debug.LogError($"No se pudo construir el andén curvo de {tramo.name}: la vía no tiene longitud.");
            return;
        }

        int indiceCentro = 0;
        float distanciaCentro = float.PositiveInfinity;
        for (int i = 0; i < puntos.Count; i++)
        {
            float distancia = DistanciaHorizontal(puntos[i], centroEstacion);
            if (distancia < distanciaCentro)
            {
                distanciaCentro = distancia;
                indiceCentro = i;
            }
        }

        int segmentos = Mathf.CeilToInt(ConfiguracionEscala.LargoEstacion / 0.5f);
        List<Vector3> vertices = new List<Vector3>((segmentos + 1) * 4);
        List<int> triangulos = new List<int>(segmentos * 24 + 12);
        float mitadAncho = ConfiguracionEscala.AnchoPlataforma * 0.5f;
        float distanciaCentroRuta = distancias[indiceCentro];

        for (int i = 0; i <= segmentos; i++)
        {
            float desplazamientoLongitudinal =
                -ConfiguracionEscala.LargoEstacion * 0.5f +
                ConfiguracionEscala.LargoEstacion * i / segmentos;
            float distanciaRuta = distanciaCentroRuta + desplazamientoLongitudinal;
            Vector3 punto = ObtenerPuntoRuta(puntos, distancias, distanciaRuta);
            Vector3 tangente = ObtenerTangenteRuta(puntos, distancias, distanciaRuta);
            Vector3 lateral = Vector3.Cross(Vector3.up, tangente).normalized;
            float centroLateral = lado * desplazamientoLateral;
            Vector3 borde1 = punto + lateral * (centroLateral - mitadAncho);
            Vector3 borde2 = punto + lateral * (centroLateral + mitadAncho);

            borde1.y = 0f;
            borde2.y = 0f;
            vertices.Add(plataforma.transform.InverseTransformPoint(borde1 + Vector3.up * ConfiguracionEscala.AltoPlataforma));
            vertices.Add(plataforma.transform.InverseTransformPoint(borde2 + Vector3.up * ConfiguracionEscala.AltoPlataforma));
            vertices.Add(plataforma.transform.InverseTransformPoint(borde1));
            vertices.Add(plataforma.transform.InverseTransformPoint(borde2));
        }

        for (int i = 0; i < segmentos; i++)
        {
            int actual = i * 4;
            int siguiente = actual + 4;
            AgregarCuadrilatero(triangulos, actual, siguiente, siguiente + 1, actual + 1);
            AgregarCuadrilatero(triangulos, actual + 2, actual + 3, siguiente + 3, siguiente + 2);
            AgregarCuadrilatero(triangulos, actual, actual + 2, siguiente + 2, siguiente);
            AgregarCuadrilatero(triangulos, actual + 1, siguiente + 1, siguiente + 3, actual + 3);
        }

        int ultimo = segmentos * 4;
        AgregarCuadrilatero(triangulos, 0, 1, 3, 2);
        AgregarCuadrilatero(triangulos, ultimo, ultimo + 2, ultimo + 3, ultimo + 1);

        MeshFilter filtro = plataforma.GetComponent<MeshFilter>();
        Mesh malla = filtro.sharedMesh;
        if (malla == null)
        {
            malla = new Mesh { name = $"{plataforma.name}_MallaCurva" };
            filtro.sharedMesh = malla;
        }
        else
            malla.Clear();

        malla.SetVertices(vertices);
        malla.SetTriangles(triangulos, 0);
        malla.RecalculateNormals();
        malla.RecalculateBounds();
    }

    private Vector3 ObtenerPuntoRuta(List<Vector3> puntos, List<float> distancias, float distancia)
    {
        if (distancia <= 0f)
        {
            Vector3 direccion = puntos[1] - puntos[0];
            direccion.y = 0f;
            direccion.Normalize();
            return puntos[0] + direccion * distancia;
        }

        int ultimoIndice = puntos.Count - 1;
        if (distancia >= distancias[ultimoIndice])
        {
            Vector3 direccion = puntos[ultimoIndice] - puntos[ultimoIndice - 1];
            direccion.y = 0f;
            direccion.Normalize();
            return puntos[ultimoIndice] + direccion * (distancia - distancias[ultimoIndice]);
        }

        for (int i = 1; i < puntos.Count; i++)
        {
            if (distancia > distancias[i]) continue;

            float longitud = distancias[i] - distancias[i - 1];
            if (longitud <= 0.0001f) continue;
            float t = (distancia - distancias[i - 1]) / longitud;
            return Vector3.Lerp(puntos[i - 1], puntos[i], t);
        }

        return puntos[ultimoIndice];
    }

    private Vector3 ObtenerTangenteRuta(List<Vector3> puntos, List<float> distancias, float distancia)
    {
        const float semiventana = 0.1f;
        Vector3 tangente = ObtenerPuntoRuta(puntos, distancias, distancia + semiventana) -
            ObtenerPuntoRuta(puntos, distancias, distancia - semiventana);
        tangente.y = 0f;
        if (tangente.sqrMagnitude <= 0.0001f)
            tangente = puntos[puntos.Count - 1] - puntos[0];
        return tangente.normalized;
    }

    private float DistanciaHorizontal(Vector3 a, Vector3 b)
    {
        return Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
    }

    private void AgregarCuadrilatero(List<int> triangulos, int a, int b, int c, int d)
    {
        triangulos.Add(a);
        triangulos.Add(b);
        triangulos.Add(c);
        triangulos.Add(a);
        triangulos.Add(c);
        triangulos.Add(d);
    }

    public void OcultarPreview()
    {
        if (previewEstacion != null) previewEstacion.SetActive(false);
    }
}
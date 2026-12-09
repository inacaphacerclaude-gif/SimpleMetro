using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(ConstructorVias))]
public class ConstructorCruces : MonoBehaviour
{
    [Header("Construcción de Cruces en X")]
    [SerializeField] private GameObject prefabCruceX;
    [SerializeField] private float costoCruceX = 12000f;
    [SerializeField] private float radioEngancheVia = 6f;
    [SerializeField] private float distanciaMinimaEntreCruces = 22f;

    private ConstructorVias constructorVias;
    private GameObject previewCruce;
    private Renderer[] previewRenderers = new Renderer[0];
    private TramoVia tramoDetectado;
    private Vector3 puntoEnganche;
    private Quaternion rotacionEnganche;
    private bool posicionValida;
    private bool avisoPrefabMostrado;
    private string motivoInvalidez = "Acerca el cursor a una vía doble.";

    public float CostoCruceX => costoCruceX;

    public static readonly List<CruceX> CrucesConstruidos = new List<CruceX>();

    private void Awake()
    {
        constructorVias = GetComponent<ConstructorVias>();
        CrucesConstruidos.RemoveAll(cruce => cruce == null);
        foreach (CruceX cruce in FindObjectsByType<CruceX>(FindObjectsSortMode.None))
        {
            if (cruce != null && cruce.gameObject.activeInHierarchy &&
                !cruce.name.StartsWith("Preview_") && !CrucesConstruidos.Contains(cruce))
                CrucesConstruidos.Add(cruce);
        }
        CrearPreview();
    }

    private void CrearPreview()
    {
        if (prefabCruceX == null)
        {
            if (!avisoPrefabMostrado)
            {
                Debug.LogWarning("Asigna un modelo prefab de Cruce X para habilitar esta herramienta.");
                avisoPrefabMostrado = true;
            }
            return;
        }

        CruceX crucePreview = CrearInstanciaCruce(
            "Preview_CruceX",
            transform,
            Vector3.zero,
            Quaternion.identity);
        previewCruce = crucePreview.gameObject;
        previewCruce.SetActive(false);
        previewRenderers = previewCruce.GetComponentsInChildren<Renderer>(true);

        foreach (Collider col in previewCruce.GetComponentsInChildren<Collider>(true))
            col.enabled = false;
    }

    public void ActualizarPreview(Vector3 cursor, float presupuesto)
    {
        tramoDetectado = null;
        posicionValida = false;

        if (previewCruce == null || constructorVias == null)
        {
            motivoInvalidez = "Asigna un modelo prefab de Cruce X en el Inspector.";
            if (previewCruce != null) previewCruce.SetActive(false);
            return;
        }

        int indiceCentro = -1;
        float mejorDist = radioEngancheVia;

        foreach (TramoVia tramo in constructorVias.todosLosTramos)
        {
            if (tramo.tipoVia != TipoVia.ViaDoble ||
                tramo.puntosCarrilIda == null ||
                tramo.puntosCarrilVuelta == null)
                continue;

            List<Vector3> centrosCarriles = CalcularCentrosEntreCarriles(tramo);
            for (int i = 1; i < centrosCarriles.Count - 1; i++)
            {
                float d = Vector2.Distance(
                    new Vector2(cursor.x, cursor.z),
                    new Vector2(centrosCarriles[i].x, centrosCarriles[i].z)
                );
                if (d < mejorDist)
                {
                    mejorDist = d;
                    tramoDetectado = tramo;
                    indiceCentro = i;
                }
            }
        }

        if (tramoDetectado == null || indiceCentro < 0)
        {
            motivoInvalidez = "Acerca el cursor a una vía doble recta.";
            previewCruce.SetActive(false);
            return;
        }

        List<Vector3> centros = CalcularCentrosEntreCarriles(tramoDetectado);
        puntoEnganche = centros[indiceCentro];
        puntoEnganche.y -= ConfiguracionEscala.AlturaRielSobreSuelo;

        // Calcular tangente exacta tomando ±10m (mitad de LargoCruceX) sobre el eje central
        float semiLargo = ConfiguracionEscala.LargoCruceX * 0.5f;
        int idxAtras = RetrocederMetros(centros, indiceCentro, semiLargo, out float distAtras);
        int idxAdelante = AvanzarMetros(centros, indiceCentro, semiLargo, out float distAdelante);

        Vector3 dir = (centros[idxAdelante] - centros[idxAtras]);
        if (dir.sqrMagnitude < 0.001f) dir = Vector3.forward;
        dir.Normalize();

        rotacionEnganche = Quaternion.LookRotation(dir, Vector3.up);
        previewCruce.transform.SetPositionAndRotation(puntoEnganche, rotacionEnganche);
        previewCruce.transform.localScale = Vector3.one;
        previewCruce.SetActive(true);

        CruceX crucePreview = previewCruce.GetComponent<CruceX>();
        bool anclajesValidos = crucePreview != null && crucePreview.TieneAnclajes;

        Vector3 dirPrev = centros[indiceCentro] - centros[indiceCentro - 1];
        Vector3 dirNext = centros[indiceCentro + 1] - centros[indiceCentro];
        dirPrev.y = 0f;
        dirNext.y = 0f;
        bool esRecto = dirPrev.sqrMagnitude > 0.0001f &&
                       dirNext.sqrMagnitude > 0.0001f &&
                       Vector3.Angle(dirPrev, dirNext) < 2.5f;

        bool espacioEnTramo = distAtras >= semiLargo - 1.0f && distAdelante >= semiLargo - 1.0f;
        bool espacioLibre = !HayCruceCercano(tramoDetectado, puntoEnganche);

        float separacionEstacion = ConfiguracionEscala.DistanciaMinimaEstacionCruce;
        bool fueraDeAndenes = !HayEstacionCercana(puntoEnganche, separacionEstacion);
        bool dineroSuficiente = presupuesto >= costoCruceX;
        bool bloqueadoPorTren = HayTrenCercano(puntoEnganche) ||
            !PuedeVincularCruceEnRed(crucePreview);

        posicionValida = anclajesValidos && espacioEnTramo && esRecto &&
                         espacioLibre && fueraDeAndenes && dineroSuficiente &&
                         !bloqueadoPorTren;

        motivoInvalidez = posicionValida
            ? "Cruce X válido. Haz clic para construir."
            : !anclajesValidos ? "No se pudieron crear los anclajes del Cruce X."
            : bloqueadoPorTren ? "BLOQUEADO: Hay un tren pasando por este punto."
            : !espacioEnTramo ? "Acércate más al interior del tramo recto (necesita 20 m)."
            : !esRecto ? "La vía debe ser recta para instalar un Cruce X."
            : !espacioLibre ? "Ya hay un Cruce X demasiado cerca."
            : !fueraDeAndenes ? "Demasiado cerca de una estación."
            : "Presupuesto insuficiente para construir el Cruce X.";

        Color color = posicionValida
            ? new Color(0.1f, 0.9f, 0.2f, 0.65f)
            : new Color(0.95f, 0.15f, 0.15f, 0.65f);
        AplicarColorPreview(color);
    }

    private static List<Vector3> CalcularCentrosEntreCarriles(TramoVia tramo)
    {
        int cantidad = Mathf.Min(tramo.puntosCarrilIda.Count, tramo.puntosCarrilVuelta.Count);
        List<Vector3> centros = new List<Vector3>(cantidad);
        for (int i = 0; i < cantidad; i++)
        {
            Vector3 centro = (tramo.puntosCarrilIda[i] + tramo.puntosCarrilVuelta[i]) * 0.5f;
            centros.Add(centro);
        }
        return centros;
    }

    private void AplicarColorPreview(Color color)
    {
        foreach (Renderer renderer in previewRenderers)
        {
            renderer.material.color = color;
            if (renderer.material.HasProperty("_BaseColor"))
                renderer.material.SetColor("_BaseColor", color);
        }
    }

    public string ObtenerEstadoTexto() => motivoInvalidez;

    public void OcultarPreview()
    {
        if (previewCruce != null)
            previewCruce.SetActive(false);
    }

    public void IntentarConstruir(ref float presupuesto)
    {
        if (!posicionValida || tramoDetectado == null || prefabCruceX == null) return;

        CruceX crucePreview = previewCruce != null
            ? previewCruce.GetComponent<CruceX>()
            : null;
        if (HayTrenCercano(puntoEnganche) || !PuedeVincularCruceEnRed(crucePreview))
        {
            posicionValida = false;
            motivoInvalidez = "BLOQUEADO: Hay un tren pasando por este punto.";
            AplicarColorPreview(new Color(0.95f, 0.15f, 0.15f, 0.65f));
            return;
        }

        CruceX cruce = CrearInstanciaCruce(
            $"CruceX_{tramoDetectado.name}",
            tramoDetectado.transform,
            previewCruce.transform.position,
            rotacionEnganche);
        if (cruce == null || !cruce.TieneAnclajes)
        {
            if (cruce != null)
                Destroy(cruce.gameObject);
            Debug.LogError("No se pudieron crear el componente o los anclajes del Cruce X.");
            return;
        }

        cruce.tramoAsociado = tramoDetectado;
        cruce.GenerarNuevoIdRedBloques();
        if (!constructorVias.VincularCruceEnRed(tramoDetectado, cruce))
        {
            Destroy(cruce.gameObject);
            return;
        }

        CrucesConstruidos.RemoveAll(c => c == null);
        CrucesConstruidos.Add(cruce);

        // Ocultar los 20 m exactos de vías, durmientes, balasto, postes y cables bajo el cruce
        tramoDetectado.OcultarVisualesBajoCruce(
            puntoEnganche,
            rotacionEnganche * Vector3.forward,
            ConfiguracionEscala.LargoCruceX
        );

        presupuesto -= costoCruceX;
        Debug.Log($"Cruce en X construido en el eje de {tramoDetectado.name}.");
    }

    private bool PuedeVincularCruceEnRed(CruceX cruce)
    {
        if (constructorVias == null || tramoDetectado == null ||
            cruce == null || !cruce.TieneAnclajes)
            return false;

        GestorRedBloques gestor = constructorVias.GestorRedBloquesActual;
        if (gestor == null)
            return false;

        for (int carrilOrigen = 1; carrilOrigen <= 2; carrilOrigen++)
        {
            for (int carrilDestino = 1; carrilDestino <= 2; carrilDestino++)
            {
                List<Vector3> ruta = cruce.ObtenerRuta(carrilOrigen, carrilDestino);
                if (ruta.Count < 2)
                    return false;

                string idCarrilOrigen = ObtenerIdCarrilMasCercano(tramoDetectado, ruta[0]);
                string idCarrilDestino = ObtenerIdCarrilMasCercano(
                    tramoDetectado,
                    ruta[ruta.Count - 1]);
                if (!gestor.PuedeConectarTramoEnPunto(idCarrilOrigen, ruta[0]) ||
                    !gestor.PuedeConectarTramoEnPunto(
                        idCarrilDestino,
                        ruta[ruta.Count - 1]))
                    return false;
            }
        }

        return true;
    }

    private static bool HayTrenCercano(Vector3 punto)
    {
        float distanciaMinimaCuadrada =
            GestorRedBloques.DistanciaMinimaTrenDivisionMetros *
            GestorRedBloques.DistanciaMinimaTrenDivisionMetros;

        CentroControlTrafico centroControl = CentroControlTrafico.Instancia;
        if (centroControl != null)
        {
            foreach (ControladorTren tren in centroControl.TrenesRegistrados)
            {
                if (EstaCercaDelPunto(tren, punto, distanciaMinimaCuadrada))
                    return true;
            }
            return false;
        }

        ControladorTren[] trenes =
            FindObjectsByType<ControladorTren>(FindObjectsSortMode.None);
        for (int i = 0; i < trenes.Length; i++)
        {
            if (EstaCercaDelPunto(trenes[i], punto, distanciaMinimaCuadrada))
                return true;
        }
        return false;
    }

    private static bool EstaCercaDelPunto(
        ControladorTren tren,
        Vector3 punto,
        float distanciaMinimaCuadrada)
    {
        if (tren == null || !tren.isActiveAndEnabled || !tren.Inicializado)
            return false;

        Vector3 posicionTren = tren.EvaluarPuntoEnRuta(tren.PosicionCentroMetros);
        Vector2 delta = new Vector2(
            posicionTren.x - punto.x,
            posicionTren.z - punto.z);
        return delta.sqrMagnitude < distanciaMinimaCuadrada;
    }

    private static string ObtenerIdCarrilMasCercano(TramoVia tramo, Vector3 punto)
    {
        TramoVia.ObtenerProyeccionMasCercana(
            tramo.puntosCarrilIda,
            punto,
            float.MaxValue,
            out Vector3 proyeccionIda,
            out _,
            out _);
        TramoVia.ObtenerProyeccionMasCercana(
            tramo.puntosCarrilVuelta,
            punto,
            float.MaxValue,
            out Vector3 proyeccionVuelta,
            out _,
            out _);

        return Vector3.SqrMagnitude(punto - proyeccionIda) <=
               Vector3.SqrMagnitude(punto - proyeccionVuelta)
            ? tramo.ObtenerIdRedBloques()
            : tramo.ObtenerIdRedBloques(true);
    }

    private CruceX CrearInstanciaCruce(
        string nombre,
        Transform padre,
        Vector3 posicion,
        Quaternion rotacion)
    {
        GameObject raiz = new GameObject(nombre);
        raiz.transform.SetParent(padre, false);
        raiz.transform.SetPositionAndRotation(posicion, rotacion);
        raiz.transform.localScale = Vector3.one;

        GameObject modelo = Instantiate(prefabCruceX, raiz.transform, false);
        modelo.name = "ModeloCruceX";
        modelo.transform.localPosition = Vector3.zero;
        modelo.transform.localRotation = Quaternion.identity;
        modelo.transform.localScale = Vector3.one;

        CruceX cruce = raiz.AddComponent<CruceX>();
        cruce.CentrarMallaEnOrigen();
        cruce.CrearAnclajesPredeterminados();
        return cruce;
    }

    private int RetrocederMetros(List<Vector3> pts, int idxInicio, float metros, out float acumulada)
    {
        acumulada = 0f;
        for (int i = idxInicio; i > 0; i--)
        {
            acumulada += Vector2.Distance(
                new Vector2(pts[i].x, pts[i].z),
                new Vector2(pts[i - 1].x, pts[i - 1].z)
            );
            if (acumulada >= metros) return i - 1;
        }
        return 0;
    }

    private int AvanzarMetros(List<Vector3> pts, int idxInicio, float metros, out float acumulada)
    {
        acumulada = 0f;
        for (int i = idxInicio; i < pts.Count - 1; i++)
        {
            acumulada += Vector2.Distance(
                new Vector2(pts[i].x, pts[i].z),
                new Vector2(pts[i + 1].x, pts[i + 1].z)
            );
            if (acumulada >= metros) return i + 1;
        }
        return pts.Count - 1;
    }

    public bool HayCruceEnRadio(Vector3 punto, float radio)
    {
        foreach (CruceX cruce in CrucesConstruidos)
        {
            if (cruce == null) continue;
            if (Vector3.Distance(
                new Vector3(cruce.transform.position.x, 0f, cruce.transform.position.z),
                new Vector3(punto.x, 0f, punto.z)) < radio)
                return true;
        }
        return false;
    }

    private bool HayEstacionCercana(Vector3 punto, float radio)
    {
        foreach (Estacion estacion in FindObjectsByType<Estacion>(FindObjectsSortMode.None))
        {
            if (estacion == null) continue;
            if (Vector3.Distance(
                new Vector3(estacion.PuntoVia.x, 0f, estacion.PuntoVia.z),
                new Vector3(punto.x, 0f, punto.z)) < radio)
                return true;
        }
        return false;
    }

    private bool HayCruceCercano(TramoVia tramo, Vector3 punto)
    {
        foreach (CruceX cruce in CrucesConstruidos)
        {
            if (cruce == null || cruce.tramoAsociado != tramo) continue;
            if (Vector3.Distance(cruce.transform.position, punto) < distanciaMinimaEntreCruces)
                return true;
        }
        return false;
    }
}
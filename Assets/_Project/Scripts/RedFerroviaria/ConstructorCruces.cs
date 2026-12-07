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
                Debug.LogWarning("Asigna un prefabCruceX con el componente CruceX y sus cuatro anclajes para habilitar esta herramienta.");
                avisoPrefabMostrado = true;
            }
            return;
        }

        previewCruce = Instantiate(prefabCruceX, transform);
        previewCruce.name = "Preview_CruceX";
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
            motivoInvalidez = "Asigna un prefab Cruce X en el Inspector.";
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

        float separacionEstacion = (ConfiguracionEscala.LargoEstacion + ConfiguracionEscala.LargoCruceX) * 0.5f - 1.0f;
        bool fueraDeAndenes = !HayEstacionCercana(puntoEnganche, separacionEstacion);
        bool dineroSuficiente = presupuesto >= costoCruceX;

        posicionValida = anclajesValidos && espacioEnTramo && esRecto &&
                         espacioLibre && fueraDeAndenes && dineroSuficiente;

        motivoInvalidez = posicionValida
            ? "Cruce X válido. Haz clic para construir."
            : !anclajesValidos ? "El prefab debe tener CruceX y sus cuatro anclajes."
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

        GameObject objeto = Instantiate(
            prefabCruceX,
            previewCruce.transform.position,
            rotacionEnganche,
            tramoDetectado.transform
        );
        objeto.transform.localScale = Vector3.one;
        objeto.name = $"CruceX_{tramoDetectado.name}";

        CruceX cruce = objeto.GetComponent<CruceX>();
        if (cruce == null || !cruce.TieneAnclajes)
        {
            Destroy(objeto);
            Debug.LogError("El prefabCruceX debe tener CruceX y los cuatro anclajes asignados.");
            return;
        }

        cruce.tramoAsociado = tramoDetectado;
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

    public CruceX BuscarCruceConectado(TramoVia tramo, Vector3 puntoReferencia, float distanciaMaxima)
    {
        CruceX mejorCruce = null;
        float mejorDistancia = distanciaMaxima;

        foreach (CruceX cruce in CrucesConstruidos)
        {
            if (cruce == null || !cruce.EstaConectadoA(tramo)) continue;

            float distancia = Vector3.Distance(
                new Vector3(cruce.transform.position.x, 0f, cruce.transform.position.z),
                new Vector3(puntoReferencia.x, 0f, puntoReferencia.z)
            );
            if (distancia < mejorDistancia)
            {
                mejorDistancia = distancia;
                mejorCruce = cruce;
            }
        }
        return mejorCruce;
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
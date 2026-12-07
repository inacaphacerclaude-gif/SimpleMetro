using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(ConstructorVias))]
public class ConstructorDesvios : MonoBehaviour
{
    [Header("Prefabs de Desvío")]
    [SerializeField] private GameObject prefabDesvioDerecha;
    [SerializeField] private GameObject prefabDesvioIzquierda;
    [SerializeField] private float costoDesvio = 8500f;

    [Header("Configuración")]
    [SerializeField] private float radioEngancheVia = 6f;

    private ConstructorVias constructorVias;
    private GameObject previewDesvio;
    private Renderer[] previewRenderers = new Renderer[0];
    private TramoVia tramoDetectado;
    private Vector3 puntoEnganche;
    private Quaternion rotacionEnganche;
    private bool posicionValida;
    private string motivoInvalidez = "Acerca el cursor a una vía.";
    private bool esIzquierda;

    public float CostoDesvio => costoDesvio;

    private void Awake()
    {
        constructorVias = GetComponent<ConstructorVias>();
    }

    public void ActualizarPreview(Vector3 cursor, float presupuesto)
    {
        tramoDetectado = null;
        posicionValida = false;

        if (constructorVias == null)
        {
            motivoInvalidez = "No se encontró ConstructorVias.";
            OcultarPreview();
            return;
        }

        foreach (TramoVia tramo in constructorVias.todosLosTramos)
        {
            if (tramo != null &&
                tramo.ObtenerPuntoMasCercano(cursor, radioEngancheVia, out Vector3 pExacto, out Vector3 dirRiel))
            {
                tramoDetectado = tramo;
                puntoEnganche = pExacto;
                rotacionEnganche = Quaternion.LookRotation(dirRiel);
                break;
            }
        }

        if (tramoDetectado == null)
        {
            motivoInvalidez = "Acerca el cursor a una vía.";
            OcultarPreview();
            return;
        }

        GameObject prefab = esIzquierda ? prefabDesvioIzquierda : prefabDesvioDerecha;
        if (prefab == null)
        {
            motivoInvalidez = "Falta asignar el prefab del desvío en el Inspector.";
            OcultarPreview();
            return;
        }

        if (previewDesvio == null)
        {
            previewDesvio = Instantiate(prefab, transform);
            previewDesvio.name = "Preview_Desvio";
            previewRenderers = previewDesvio.GetComponentsInChildren<Renderer>(true);
            foreach (Collider col in previewDesvio.GetComponentsInChildren<Collider>(true))
                col.enabled = false;
        }

        previewDesvio.transform.SetPositionAndRotation(puntoEnganche, rotacionEnganche);
        previewDesvio.SetActive(true);

        DesvioVia desvioPreview = previewDesvio.GetComponent<DesvioVia>();
        if (desvioPreview == null || !desvioPreview.TieneAnclajes)
        {
            motivoInvalidez = "El prefab debe tener DesvioVia y sus tres anclajes asignados.";
            AplicarColorPreview(new Color(0.95f, 0.15f, 0.15f, 0.65f));
            return;
        }

        posicionValida = presupuesto >= costoDesvio;
        motivoInvalidez = posicionValida
            ? "Desvío válido. Haz clic para construir."
            : "Presupuesto insuficiente.";
        AplicarColorPreview(posicionValida
            ? new Color(0.1f, 0.9f, 0.2f, 0.65f)
            : new Color(0.95f, 0.15f, 0.15f, 0.65f));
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
        if (previewDesvio != null)
            previewDesvio.SetActive(false);
    }

    public void AlternarLado()
    {
        esIzquierda = !esIzquierda;
        if (previewDesvio != null)
        {
            Destroy(previewDesvio);
            previewDesvio = null;
            previewRenderers = new Renderer[0];
        }
    }

    public void IntentarConstruir(ref float presupuesto)
    {
        if (!posicionValida || tramoDetectado == null) return;

        GameObject prefab = esIzquierda ? prefabDesvioIzquierda : prefabDesvioDerecha;
        if (prefab == null) return;

        GameObject objeto = Instantiate(
            prefab,
            puntoEnganche,
            rotacionEnganche,
            tramoDetectado.transform
        );

        objeto.name = $"Desvio_{(esIzquierda ? "Izq" : "Der")}_{tramoDetectado.name}";
        DesvioVia desvio = objeto.GetComponent<DesvioVia>();

        if (desvio == null || !desvio.TieneAnclajes)
        {
            Destroy(objeto);
            Debug.LogError("El prefab del desvío debe tener el script DesvioVia y sus anclajes asignados.");
            return;
        }

        desvio.ConfigurarDesvio();
        constructorVias.todosLosTramos.Add(desvio);
        tramoDetectado.tramosConectadosFin.Add(desvio);
        desvio.tramosConectadosInicio.Add(tramoDetectado);

        presupuesto -= costoDesvio;
        Debug.Log("Desvío construido y registrado en el grafo.");
    }
}

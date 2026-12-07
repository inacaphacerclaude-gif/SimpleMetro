using UnityEngine;

public class Estacion : MonoBehaviour
{
    public string nombreEstacion = "Estación";
    public TramoVia tramoAsociado;

    [Header("Feedback Visual")]
    public Color colorNormal = new Color(0.82f, 0.84f, 0.88f);
    public Color colorHover = new Color(1f, 0.92f, 0.25f);
    public Color colorSeleccionada = new Color(0.2f, 0.85f, 1f);

    private Renderer[] renderers;
    private bool estaSeleccionada = false;

    public Vector3 PuntoVia => transform.position;

    void Awake()
    {
        renderers = GetComponentsInChildren<Renderer>();
        AplicarColor(colorNormal);
    }

    public void SetHover(bool activo)
    {
        if (estaSeleccionada) return;
        AplicarColor(activo ? colorHover : colorNormal);
    }

    public void SetSeleccionada(bool seleccionada)
    {
        estaSeleccionada = seleccionada;
        AplicarColor(seleccionada ? colorSeleccionada : colorNormal);
    }

    private void AplicarColor(Color c)
    {
        if (renderers == null || renderers.Length == 0)
            renderers = GetComponentsInChildren<Renderer>();

        foreach (var r in renderers)
        {
            if (r == null) continue;
            r.material.color = c;
            if (r.material.HasProperty("_BaseColor"))
                r.material.SetColor("_BaseColor", c);
        }
    }
}
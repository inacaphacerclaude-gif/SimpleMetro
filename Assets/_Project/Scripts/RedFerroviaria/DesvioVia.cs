using UnityEngine;

public class DesvioVia : MonoBehaviour
{
    [Header("Anclajes del Desvío")]
    public Transform anclajeEntrada;
    public Transform anclajeRecto;
    public Transform anclajeDesvio;

    [Header("Estado de la Aguja")]
    public bool estaDesviado;

    [Header("Visuales (Opcional)")]
    [SerializeField] private Transform agujaMovil;
    [SerializeField] private float anguloDesviado = 5f;

    [HideInInspector] public TramoVia tramoOriginal;
    [HideInInspector] public TramoVia tramoDesvio;
    [HideInInspector] public Vector3 puntoEnganche;
    public bool EnCarrilVuelta { get; private set; }

    private Quaternion rotacionAgujaOriginal;

    public bool TieneAnclajes => anclajeEntrada != null && anclajeRecto != null && anclajeDesvio != null;

    private void Awake()
    {
        if (agujaMovil != null)
            rotacionAgujaOriginal = agujaMovil.localRotation;
    }

    public bool ConfigurarDesvio(
        TramoVia original,
        Vector3 punto,
        TramoVia ramal,
        ConstructorVias constructorVias,
        bool carrilVuelta = false)
    {
        if (original == null || ramal == null || constructorVias == null)
        {
            Debug.LogError("No se puede registrar el desvío: falta el tramo original, el ramal o ConstructorVias.", this);
            return false;
        }

        tramoOriginal = original;
        tramoDesvio = ramal;
        puntoEnganche = punto;
        EnCarrilVuelta = carrilVuelta;

        if (!constructorVias.todosLosDesvios.Contains(this))
            constructorVias.todosLosDesvios.Add(this);
        if (!constructorVias.todosLosTramos.Contains(ramal))
            constructorVias.todosLosTramos.Add(ramal);

        return true;
    }

    public void CambiarAguja(bool desviar)
    {
        estaDesviado = desviar;
        if (agujaMovil != null)
        {
            agujaMovil.localRotation = estaDesviado
                ? rotacionAgujaOriginal * Quaternion.Euler(0, anguloDesviado, 0)
                : rotacionAgujaOriginal;
        }
    }

    private void OnDrawGizmos()
    {
        if (tramoOriginal != null)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawSphere(puntoEnganche, 0.35f);
        }

        if (tramoDesvio != null && tramoDesvio.puntosCurva != null && tramoDesvio.puntosCurva.Count > 0)
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawSphere(tramoDesvio.puntosCurva[tramoDesvio.puntosCurva.Count - 1], 0.5f);
        }
    }
}

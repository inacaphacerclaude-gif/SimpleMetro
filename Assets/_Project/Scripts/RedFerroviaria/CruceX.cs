using System.Collections.Generic;
using UnityEngine;

public class CruceX : MonoBehaviour
{
    [Header("Anclajes del prefab (en X = ±2.0, Z = ±10.0, Y = 0)")]
    public Transform entradaCarril1;
    public Transform salidaCarril1;
    public Transform entradaCarril2;
    public Transform salidaCarril2;

    [Header("Waypoints opcionales de las rutas")]
    [SerializeField] private Transform[] waypointsRectoAnden1 = new Transform[0];
    [SerializeField] private Transform[] waypointsRectoAnden2 = new Transform[0];
    [SerializeField] private Transform[] waypointsCruzadoAnden2 = new Transform[0];
    [SerializeField] private Transform[] waypointsCruzadoAnden1 = new Transform[0];

    [Header("Estado de ocupación")]
    public bool trenEnAnden1;
    public bool trenEnAnden2;
    public bool ocupadoPorTren;
    [HideInInspector] public TramoVia tramoAsociado;

    private bool mallaCentrada;
    private Tren trenAsignadoAnden1;
    private Tren trenAsignadoAnden2;
    private Tren trenOcupandoCruce;

    private void Awake()
    {
        ocupadoPorTren = false;
        trenOcupandoCruce = null;
        CentrarMallaEnOrigen();
    }

    public void CentrarMallaEnOrigen()
    {
        if (mallaCentrada) return;

        MeshFilter[] filtros = GetComponentsInChildren<MeshFilter>(true);
        if (filtros.Length == 0) return;

        Bounds boundsLocal = new Bounds();
        bool inicializado = false;

        foreach (MeshFilter filtro in filtros)
        {
            if (filtro.sharedMesh == null) continue;

            Bounds boundsMalla = filtro.sharedMesh.bounds;
            Vector3[] esquinas =
            {
                new Vector3(boundsMalla.min.x, boundsMalla.min.y, boundsMalla.min.z),
                new Vector3(boundsMalla.max.x, boundsMalla.min.y, boundsMalla.min.z),
                new Vector3(boundsMalla.min.x, boundsMalla.max.y, boundsMalla.min.z),
                new Vector3(boundsMalla.max.x, boundsMalla.max.y, boundsMalla.min.z),
                new Vector3(boundsMalla.min.x, boundsMalla.min.y, boundsMalla.max.z),
                new Vector3(boundsMalla.max.x, boundsMalla.min.y, boundsMalla.max.z),
                new Vector3(boundsMalla.min.x, boundsMalla.max.y, boundsMalla.max.z),
                new Vector3(boundsMalla.max.x, boundsMalla.max.y, boundsMalla.max.z)
            };

            foreach (Vector3 esquina in esquinas)
            {
                Vector3 enCruce = transform.InverseTransformPoint(filtro.transform.TransformPoint(esquina));
                if (!inicializado)
                {
                    boundsLocal = new Bounds(enCruce, Vector3.zero);
                    inicializado = true;
                }
                else
                {
                    boundsLocal.Encapsulate(enCruce);
                }
            }
        }

        if (!inicializado) return;

        Vector3 delta = new Vector3(
            -boundsLocal.center.x,
            0.02f - boundsLocal.min.y,
            -boundsLocal.center.z
        );
        HashSet<Transform> hijosVisuales = new HashSet<Transform>();

        foreach (MeshFilter filtro in filtros)
        {
            Transform raizVisual = filtro.transform;
            while (raizVisual.parent != null && raizVisual.parent != transform)
                raizVisual = raizVisual.parent;

            if (raizVisual.parent == transform && hijosVisuales.Add(raizVisual))
                raizVisual.localPosition += delta;
        }

        mallaCentrada = true;
    }

    public bool TieneAnclajes =>
        entradaCarril1 != null &&
        salidaCarril1 != null &&
        entradaCarril2 != null &&
        salidaCarril2 != null;

    public List<Vector3> ObtenerRutaAnden(int anden, bool sentidoInverso = false)
    {
        return ObtenerRuta(1, anden, sentidoInverso);
    }

    public List<Vector3> ObtenerRuta(int carrilOrigen, int carrilDestino, bool sentidoInverso = false)
    {
        List<Vector3> ruta = new List<Vector3>();
        if (!TieneAnclajes ||
            (carrilOrigen != 1 && carrilOrigen != 2) ||
            (carrilDestino != 1 && carrilDestino != 2))
            return ruta;

        Transform entrada = carrilOrigen == 1 ? entradaCarril1 : entradaCarril2;
        Transform salida = carrilDestino == 1 ? salidaCarril1 : salidaCarril2;
        Transform[] waypoints;

        if (carrilOrigen == carrilDestino)
            waypoints = carrilOrigen == 1 ? waypointsRectoAnden1 : waypointsRectoAnden2;
        else
            waypoints = carrilOrigen == 1 ? waypointsCruzadoAnden2 : waypointsCruzadoAnden1;

        ruta.Add(entrada.position);
        foreach (Transform waypoint in waypoints)
        {
            if (waypoint != null)
                ruta.Add(waypoint.position);
        }
        ruta.Add(salida.position);

        if (sentidoInverso)
            ruta.Reverse();

        return ruta;
    }

    public int SolicitarAnden(Tren tren)
    {
        if (tren == null) return 0;
        if (trenAsignadoAnden1 == tren) return 1;
        if (trenAsignadoAnden2 == tren) return 2;

        if (!trenEnAnden1)
        {
            trenAsignadoAnden1 = tren;
            trenEnAnden1 = true;
            return 1;
        }
        if (!trenEnAnden2)
        {
            trenAsignadoAnden2 = tren;
            trenEnAnden2 = true;
            return 2;
        }
        return 0;
    }

    public void LiberarAnden(Tren tren)
    {
        if (trenAsignadoAnden1 == tren)
        {
            trenAsignadoAnden1 = null;
            trenEnAnden1 = false;
        }
        if (trenAsignadoAnden2 == tren)
        {
            trenAsignadoAnden2 = null;
            trenEnAnden2 = false;
        }
    }

    public bool IntentarReservarCruce(Tren tren)
    {
        if (tren == null || (ocupadoPorTren && trenOcupandoCruce != tren))
            return false;

        trenOcupandoCruce = tren;
        ocupadoPorTren = true;
        return true;
    }

    public void LiberarCruce(Tren tren)
    {
        if (trenOcupandoCruce != tren)
            return;

        trenOcupandoCruce = null;
        ocupadoPorTren = false;
    }

    public bool EstaOcupadoPorOtroTren(Tren tren)
    {
        return ocupadoPorTren && trenOcupandoCruce != tren;
    }

    public bool EstaConectadoA(TramoVia tramo)
    {
        return tramo != null &&
               tramo == tramoAsociado &&
               tramo.tipoVia == TipoVia.ViaDoble &&
               TieneAnclajes;
    }
}
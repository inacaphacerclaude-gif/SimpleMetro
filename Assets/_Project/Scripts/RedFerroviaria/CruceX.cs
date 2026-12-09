using System;
using System.Collections.Generic;
using UnityEngine;

public class CruceX : MonoBehaviour
{
    [SerializeField] private string idRedBloques;

    [Header("Anclajes del prefab (en X = ±2.0, Z = ±10.0)")]
    public Transform entradaCarril1;
    public Transform salidaCarril1;
    public Transform entradaCarril2;
    public Transform salidaCarril2;

    [Header("Waypoints opcionales de las rutas")]
    [SerializeField] private Transform[] waypointsRectoAnden1 = new Transform[0];
    [SerializeField] private Transform[] waypointsRectoAnden2 = new Transform[0];
    [SerializeField] private Transform[] waypointsCruzadoAnden2 = new Transform[0];
    [SerializeField] private Transform[] waypointsCruzadoAnden1 = new Transform[0];

    [HideInInspector] public TramoVia tramoAsociado;

    private bool mallaCentrada;
    public string IdRedBloques
    {
        get
        {
            if (string.IsNullOrWhiteSpace(idRedBloques))
                idRedBloques = Guid.NewGuid().ToString("N");
            return idRedBloques;
        }
    }

    public void GenerarNuevoIdRedBloques()
    {
        idRedBloques = Guid.NewGuid().ToString("N");
    }

    private void Awake()
    {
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

    public void CrearAnclajesPredeterminados()
    {
        float alturaRiel = ConfiguracionEscala.AlturaRielSobreSuelo;
        if (entradaCarril1 == null)
            entradaCarril1 = CrearAnclaje("Entrada_Carril1", -2f, alturaRiel, -10f);
        if (salidaCarril1 == null)
            salidaCarril1 = CrearAnclaje("Salida_Carril1", -2f, alturaRiel, 10f);
        if (entradaCarril2 == null)
            entradaCarril2 = CrearAnclaje("Entrada_Carril2", 2f, alturaRiel, -10f);
        if (salidaCarril2 == null)
            salidaCarril2 = CrearAnclaje("Salida_Carril2", 2f, alturaRiel, 10f);
    }

    private Transform CrearAnclaje(string nombre, float x, float y, float z)
    {
        Transform anclaje = new GameObject(nombre).transform;
        anclaje.SetParent(transform, false);
        anclaje.localPosition = new Vector3(x, y, z);
        return anclaje;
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

}
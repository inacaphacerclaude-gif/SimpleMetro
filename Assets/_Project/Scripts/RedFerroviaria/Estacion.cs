using System;
using System.Collections.Generic;
using UnityEngine;

public class Estacion : MonoBehaviour
{
    [SerializeField] private string idRedBloques;
    [SerializeField, Min(0.01f)] private float radioEngancheVia = 4f;
    [SerializeField] private GestorRedBloques gestorRedBloques;
    public string nombreEstacion = "Estación";
    public TramoVia tramoAsociado;

    [Header("Feedback Visual")]
    public Color colorNormal = new Color(0.82f, 0.84f, 0.88f);
    public Color colorHover = new Color(1f, 0.92f, 0.25f);
    public Color colorSeleccionada = new Color(0.2f, 0.85f, 1f);

    private Renderer[] renderers;
    private bool estaSeleccionada = false;
    private Vector3 puntoViaProyectado;
    private bool tieneProyeccion;
    private readonly List<string> idsAndenesRedBloques = new List<string>();

    public Vector3 PuntoVia => tieneProyeccion ? puntoViaProyectado : transform.position;
    public float DistanciaEnTramoMetros { get; private set; }
    public float RadioEngancheVia => radioEngancheVia;

    void Awake()
    {
        ResolverReferencias();
        ResolverTramoAsociado();
        ActualizarProyeccion();
        renderers = GetComponentsInChildren<Renderer>();
        AplicarColor(colorNormal);
    }

    private void OnEnable()
    {
        ResolverReferencias();
        ResolverTramoAsociado();
        ActualizarProyeccion();
    }

    private void Start()
    {
        ResolverReferencias();
        ResolverTramoAsociado();
        ActualizarProyeccion();
        RegistrarAndenesEnRed();
    }

    private void OnDestroy()
    {
        if (gestorRedBloques == null)
            return;

        for (int i = 0; i < idsAndenesRedBloques.Count; i++)
            gestorRedBloques.EliminarTramo(idsAndenesRedBloques[i]);
    }

    public bool ObtenerProyeccionEnCarril(
        List<Vector3> puntosCarril,
        out Vector3 puntoProyectado,
        out float distanciaMetros)
    {
        return TramoVia.ObtenerProyeccionMasCercana(
            puntosCarril,
            PuntoVia,
            radioEngancheVia,
            out puntoProyectado,
            out _,
            out distanciaMetros);
    }

    private void ResolverReferencias()
    {
        if (gestorRedBloques == null)
            gestorRedBloques = GetComponentInParent<GestorRedBloques>();
        if (gestorRedBloques == null)
            gestorRedBloques = FindFirstObjectByType<GestorRedBloques>();
    }

    private void ResolverTramoAsociado()
    {
        if (tramoAsociado != null &&
            tramoAsociado.ObtenerPuntoMasCercano(
                transform.position,
                radioEngancheVia,
                out _,
                out _))
            return;

        ConstructorVias constructor = FindFirstObjectByType<ConstructorVias>();
        if (constructor == null || constructor.todosLosTramos == null)
            return;

        float mejorDistanciaCuadrada = radioEngancheVia * radioEngancheVia;
        TramoVia mejorTramo = null;
        foreach (TramoVia tramo in constructor.todosLosTramos)
        {
            if (tramo == null ||
                !TramoVia.ObtenerProyeccionMasCercana(
                    tramo.puntosCentro,
                    transform.position,
                    radioEngancheVia,
                    out Vector3 proyeccion,
                    out _,
                    out _))
                continue;

            float distanciaCuadrada = (new Vector2(transform.position.x, transform.position.z) -
                new Vector2(proyeccion.x, proyeccion.z)).sqrMagnitude;
            if (distanciaCuadrada >= mejorDistanciaCuadrada)
                continue;

            mejorDistanciaCuadrada = distanciaCuadrada;
            mejorTramo = tramo;
        }

        if (mejorTramo != null)
            tramoAsociado = mejorTramo;
    }

    private void ActualizarProyeccion()
    {
        tieneProyeccion = false;
        if (tramoAsociado == null ||
            !TramoVia.ObtenerProyeccionMasCercana(
                tramoAsociado.puntosCentro,
                transform.position,
                radioEngancheVia,
                out puntoViaProyectado,
                out _,
                out float distancia))
            return;

        tieneProyeccion = true;
        DistanciaEnTramoMetros = distancia;
    }

    private void RegistrarAndenesEnRed()
    {
        if (tramoAsociado == null)
        {
            Debug.LogError($"La estación {name} no tiene un tramo asociado para registrar sus andenes.", this);
            return;
        }

        ConstructorVias constructor = FindFirstObjectByType<ConstructorVias>();
        if (constructor != null && !constructor.RegistrarTramoEnRed(tramoAsociado))
            return;

        ResolverReferencias();
        if (gestorRedBloques == null)
        {
            Debug.LogError("No hay una instancia de GestorRedBloques para registrar los andenes.", this);
            return;
        }

        if (string.IsNullOrWhiteSpace(idRedBloques))
            idRedBloques = Guid.NewGuid().ToString("N");

        string[] idsAndenes =
        {
            $"{idRedBloques}_ANDEN_1",
            $"{idRedBloques}_ANDEN_2"
        };
        RegistrarAndenEnRed(gestorRedBloques, 0, idsAndenes[0]);
        RegistrarAndenEnRed(gestorRedBloques, 1, idsAndenes[1]);

        if (tramoAsociado.tipoVia == TipoVia.ViaSimple)
            VincularAndenesViaSimple(gestorRedBloques, idsAndenes[0], idsAndenes[1]);
    }

    private void RegistrarAndenEnRed(GestorRedBloques gestor, int indice, string idAnden)
    {
        bool carrilVuelta = indice == 1 && tramoAsociado.tipoVia == TipoVia.ViaDoble;
        List<Vector3> puntosCarril = carrilVuelta
            ? tramoAsociado.puntosCarrilVuelta
            : tramoAsociado.puntosCarrilIda;
        List<Vector3> puntosAnden = ExtraerSeccionAnden(
            puntosCarril,
            transform.position,
            ConfiguracionEscala.LargoEstacion);
        if (puntosAnden.Count < 2)
        {
            Debug.LogError($"No se pudo obtener la geometría del andén {indice + 1} de {name}.", this);
            return;
        }

        string idCarril = tramoAsociado.ObtenerIdRedBloques(carrilVuelta);
        if (!gestor.BloquesPorTramo.ContainsKey(idCarril))
        {
            Debug.LogError($"El carril {idCarril} no está registrado en la red de bloques.", this);
            return;
        }

        if (!gestor.BloquesPorTramo.ContainsKey(idAnden))
        {
            gestor.RegistrarTramo(
                idAnden,
                puntosAnden,
                tramoAsociado.VelocidadMaximaMs,
                tramoAsociado.Electrificado,
                tramoAsociado.tipoVia == TipoVia.ViaSimple,
                true);
        }
        if (!idsAndenesRedBloques.Contains(idAnden))
            idsAndenesRedBloques.Add(idAnden);

        bool conectadoInicio = gestor.ConectarTramoEnPunto(
            idCarril,
            puntosAnden[0],
            idAnden);
        bool conectadoFin = conectadoInicio && gestor.ConectarTramoEnPunto(
            idCarril,
            puntosAnden[puntosAnden.Count - 1],
            idAnden,
            true);
        if (!conectadoInicio || !conectadoFin)
        {
            gestor.EliminarTramo(idAnden);
            idsAndenesRedBloques.Remove(idAnden);
            Debug.LogError($"No se pudo conectar completamente el andén {indice + 1} de {name}.", this);
            return;
        }

        VincularConflictosAnden(gestor, idCarril, idAnden, puntosAnden);
    }

    private static void VincularAndenesViaSimple(
        GestorRedBloques gestor,
        string idAndenUno,
        string idAndenDos)
    {
        if (!gestor.BloquesPorTramo.TryGetValue(idAndenUno, out List<string> andenUno) ||
            !gestor.BloquesPorTramo.TryGetValue(idAndenDos, out List<string> andenDos))
            return;

        for (int i = 0; i < andenUno.Count; i++)
        {
            for (int j = 0; j < andenDos.Count; j++)
                gestor.VincularBloquesExcluyentes(andenUno[i], andenDos[j]);
        }
    }

    private static void VincularConflictosAnden(
        GestorRedBloques gestor,
        string idCarril,
        string idAnden,
        List<Vector3> puntosAnden)
    {
        if (!gestor.BloquesPorTramo.TryGetValue(idAnden, out List<string> idsBloquesAnden))
            return;

        List<string> bloquesCarril = new List<string>();
        for (int i = 0; i < puntosAnden.Count; i++)
        {
            BloqueVia bloqueCarril = gestor.ObtenerBloqueMasCercano(idCarril, puntosAnden[i]);
            if (bloqueCarril != null && !bloquesCarril.Contains(bloqueCarril.Id))
                bloquesCarril.Add(bloqueCarril.Id);
        }

        for (int i = 0; i < idsBloquesAnden.Count; i++)
        {
            for (int j = 0; j < bloquesCarril.Count; j++)
                gestor.VincularBloquesExcluyentes(idsBloquesAnden[i], bloquesCarril[j]);
        }
    }

    private static List<Vector3> ExtraerSeccionAnden(
        List<Vector3> puntos,
        Vector3 centro,
        float longitudMetros)
    {
        List<Vector3> resultado = new List<Vector3>();
        if (puntos == null || puntos.Count < 2)
            return resultado;

        float[] distancias = new float[puntos.Count];
        float distanciaCentro = float.PositiveInfinity;
        float errorCentroCuadrado = float.PositiveInfinity;
        for (int i = 1; i < puntos.Count; i++)
        {
            Vector2 inicio = new Vector2(puntos[i - 1].x, puntos[i - 1].z);
            Vector2 delta = new Vector2(puntos[i].x - puntos[i - 1].x, puntos[i].z - puntos[i - 1].z);
            float longitud = delta.magnitude;
            distancias[i] = distancias[i - 1] + longitud;
            if (longitud <= 0.0001f)
                continue;

            Vector2 centroPlano = new Vector2(centro.x, centro.z);
            float t = Mathf.Clamp01(Vector2.Dot(centroPlano - inicio, delta) / (longitud * longitud));
            float error = (centroPlano - (inicio + delta * t)).sqrMagnitude;
            if (error >= errorCentroCuadrado)
                continue;

            errorCentroCuadrado = error;
            distanciaCentro = distancias[i - 1] + longitud * t;
        }

        float longitudTotal = distancias[distancias.Length - 1];
        if (float.IsInfinity(distanciaCentro) || longitudTotal <= 0.0001f)
            return resultado;

        float inicioRuta = Mathf.Max(0f, distanciaCentro - longitudMetros * 0.5f);
        float finRuta = Mathf.Min(longitudTotal, distanciaCentro + longitudMetros * 0.5f);
        if (finRuta - inicioRuta <= 0.0001f)
            return resultado;

        resultado.Add(ObtenerPuntoEnRuta(puntos, distancias, inicioRuta));
        for (int i = 1; i < puntos.Count - 1; i++)
        {
            if (distancias[i] > inicioRuta && distancias[i] < finRuta)
                resultado.Add(puntos[i]);
        }
        resultado.Add(ObtenerPuntoEnRuta(puntos, distancias, finRuta));
        return resultado;
    }

    private static Vector3 ObtenerPuntoEnRuta(List<Vector3> puntos, float[] distancias, float distancia)
    {
        for (int i = 1; i < puntos.Count; i++)
        {
            float longitud = distancias[i] - distancias[i - 1];
            if (longitud <= 0.0001f || distancia > distancias[i])
                continue;

            float t = Mathf.Clamp01((distancia - distancias[i - 1]) / longitud);
            return Vector3.Lerp(puntos[i - 1], puntos[i], t);
        }

        return puntos[puntos.Count - 1];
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
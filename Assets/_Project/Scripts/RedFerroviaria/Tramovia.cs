using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public enum TipoVia { ViaSimple, ViaDoble }

public class TramoVia : MonoBehaviour
{
    private static Material materialLineaCompartido;

    public static Material MaterialLineaCompartido
    {
        get
        {
            if (materialLineaCompartido == null)
            {
                Shader shader = Shader.Find("Sprites/Default");
                if (shader == null)
                    throw new InvalidOperationException("No se encontró el shader Sprites/Default.");

                materialLineaCompartido = new Material(shader)
                {
                    name = "MaterialLineaCompartido"
                };
            }

            return materialLineaCompartido;
        }
    }

    public sealed class ConexionInterior
    {
        public TramoVia TramoDestino { get; }
        public Vector3 PuntoOrigen { get; }
        public Vector3 PuntoDestino { get; }
        public List<Vector3> Geometria { get; }

        public ConexionInterior(
            TramoVia tramoDestino,
            Vector3 puntoOrigen,
            Vector3 puntoDestino,
            List<Vector3> geometria)
        {
            TramoDestino = tramoDestino;
            PuntoOrigen = puntoOrigen;
            PuntoDestino = puntoDestino;
            Geometria = new List<Vector3>(geometria);
        }
    }

    [SerializeField] private string idRedBloques;
    [SerializeField, Min(0f)] private float velocidadMaximaMs =
        ConfiguracionEscala.VelocidadMaximaEstandar;
    [SerializeField] private bool electrificado = true;

    public TipoVia tipoVia = TipoVia.ViaSimple;
    public float longitudMetros;
    public float separacionCarriles = ConfiguracionEscala.SeparacionCarriles;
    public int SentidoPreferente = 1;
    public string IdRedBloques => idRedBloques;
    public float VelocidadMaximaMs => velocidadMaximaMs;
    public bool Electrificado => electrificado;

    public Vector3 p0, p1, p2, p3;
    public Vector3 tangenteInicio;
    public Vector3 tangenteFin;

    public List<Vector3> puntosCurva = new List<Vector3>();
    public List<Vector3> puntosCentro = new List<Vector3>();
    public List<Vector3> puntosCarrilIda = new List<Vector3>();
    public List<Vector3> puntosCarrilVuelta = new List<Vector3>();

    public List<TramoVia> tramosConectadosInicio = new List<TramoVia>();
    public List<TramoVia> tramosConectadosFin = new List<TramoVia>();
    public readonly List<ConexionInterior> conexionesInteriores = new List<ConexionInterior>();

    public Estacion estacionEnTramo;

    [SerializeField] private GameObject prefabSegmentoVia;
    [SerializeField] private GameObject prefabPosteCatenaria;
    [SerializeField] private Material materialCableCatenaria;
    [SerializeField] private float grosorCableCatenaria = 0.025f;
    [SerializeField] private float largoPrefabSegmentoVia = 10f;
    [SerializeField] private float distanciaPostesCatenaria = 25f;
    [SerializeField] private float alturaCableCatenaria = 4.5f;
    [SerializeField, Min(2.2f)] private float margenExteriorPostes = 2.2f;

    // --- Vía con modelos 3D: módulos a escala fija, combinados en pocas mallas ---
    private class CarrilVia
    {
        public string nombre;
        public Vector3 escala;
        public readonly List<Vector3> centros = new List<Vector3>();
        public readonly List<Quaternion> rotaciones = new List<Quaternion>();
        public readonly HashSet<int> ocultos = new HashSet<int>();
        public readonly List<GameObject> objetos = new List<GameObject>();
        public readonly List<Mesh> mallas = new List<Mesh>();
    }

    private struct PiezaMalla
    {
        public Mesh malla;
        public Material[] materiales;
        public Matrix4x4 local;
    }

    private const int ModulosPorBloque = 400;
    private readonly List<CarrilVia> carrilesVia = new List<CarrilVia>();
    private List<PiezaMalla> piezasPrefab;
    private bool prefabLegible = true;
    private float largoRealPrefab = 0f;
    private static bool avisoLecturaMostrado = false;
    private readonly List<GameObject> postesCatenaria = new List<GameObject>();

    public void ConfigurarRedBloques(float velocidadLimiteMs, bool estaElectrificado)
    {
        if (float.IsNaN(velocidadLimiteMs) ||
            float.IsInfinity(velocidadLimiteMs) ||
            velocidadLimiteMs < 0f)
            throw new ArgumentOutOfRangeException(nameof(velocidadLimiteMs));

        velocidadMaximaMs = velocidadLimiteMs;
        electrificado = estaElectrificado;
        AsegurarIdRedBloques();
    }

    public string ObtenerIdRedBloques(bool carrilVuelta = false)
    {
        AsegurarIdRedBloques();
        if (tipoVia == TipoVia.ViaSimple)
            return idRedBloques;

        return idRedBloques + (carrilVuelta ? "_VUELTA" : "_IDA");
    }

    private void AsegurarIdRedBloques()
    {
        if (string.IsNullOrWhiteSpace(idRedBloques))
            idRedBloques = Guid.NewGuid().ToString("N");
    }

    public void ConfigurarRecursosVisuales(
        GameObject segmentoVia,
        GameObject posteCatenaria,
        Material materialCable,
        float grosorCable,
        float largoSegmento,
        float separacionPostes,
        float alturaCable,
        float margenExteriorPostes = 2.2f)
    {
        prefabSegmentoVia = segmentoVia;
        prefabPosteCatenaria = posteCatenaria;
        materialCableCatenaria = materialCable;
        grosorCableCatenaria = grosorCable;
        largoPrefabSegmentoVia = Mathf.Max(0.01f, largoSegmento);
        distanciaPostesCatenaria = Mathf.Max(1f, separacionPostes);
        alturaCableCatenaria = alturaCable;
        this.margenExteriorPostes = Mathf.Max(2.2f, margenExteriorPostes);
    }

    public int ObtenerSentidoPreferente(bool carrilVuelta = false)
    {
        if (tipoVia == TipoVia.ViaSimple)
            return 0;
        return carrilVuelta ? -SentidoPreferente : SentidoPreferente;
    }

    public void RegistrarConexionInterior(
        TramoVia tramoDestino,
        Vector3 puntoOrigen,
        Vector3 puntoDestino,
        List<Vector3> geometria)
    {
        if (tramoDestino == null)
            throw new ArgumentNullException(nameof(tramoDestino));
        if (geometria == null || geometria.Count < 2)
            throw new ArgumentException("La conexión debe tener al menos dos puntos.", nameof(geometria));

        conexionesInteriores.Add(new ConexionInterior(
            tramoDestino,
            puntoOrigen,
            puntoDestino,
            geometria));
    }

    public void Inicializar(List<Vector3> puntos, Vector3 tangIni, Vector3 tangFin, Color color, TipoVia tipo)
    {
        tipoVia = tipo;
        SentidoPreferente = tipo == TipoVia.ViaSimple
            ? 0
            : (SentidoPreferente < 0 ? -1 : 1);
        separacionCarriles = ConfiguracionEscala.SeparacionCarriles;
        tangenteInicio = tangIni;
        tangenteFin = tangFin;

        puntosCurva = new List<Vector3>(puntos);
        puntosCentro = new List<Vector3>(puntos);
        puntosCarrilIda.Clear();
        puntosCarrilVuelta.Clear();
        longitudMetros = 0f;

        if (puntos.Count >= 2)
        {
            p0 = puntos[0];
            p1 = puntos[0] + tangIni * 2f;
            p2 = puntos[puntos.Count - 1] - tangFin * 2f;
            p3 = puntos[puntos.Count - 1];
        }

        for (int i = 0; i < puntos.Count; i++)
        {
            Vector3 pt = puntos[i];
            if (i > 0) longitudMetros += Vector3.Distance(puntos[i - 1], pt);

            Vector3 tangente;
            if (i == 0 && puntos.Count > 1)
                tangente = (puntos[1] - puntos[0]).normalized;
            else if (i == puntos.Count - 1 && puntos.Count > 1)
                tangente = (puntos[i] - puntos[i - 1]).normalized;
            else if (puntos.Count > 2)
                tangente = (puntos[i + 1] - puntos[i - 1]).normalized;
            else
                tangente = Vector3.forward;

            Vector3 tangenteHorizontal = new Vector3(tangente.x, 0f, tangente.z).normalized;
            Vector3 derecha = Vector3.Cross(Vector3.up, tangenteHorizontal).normalized;

            if (tipoVia == TipoVia.ViaSimple)
            {
                puntosCarrilIda.Add(pt);
            }
            else
            {
                float offset = separacionCarriles * 0.5f;
                Vector3 carrilIda = pt + derecha * offset;
                Vector3 carrilVuelta = pt - derecha * offset;
                puntosCarrilIda.Add(carrilIda);
                puntosCarrilVuelta.Add(carrilVuelta);
            }
        }

        CrearVisuales(color);
    }

    public void Inicializar(
        List<Vector3> puntos,
        Vector3 tangIni,
        Vector3 tangFin,
        Color color,
        TipoVia tipo,
        Vector3 controlP0,
        Vector3 controlP1,
        Vector3 controlP2,
        Vector3 controlP3)
    {
        Inicializar(puntos, tangIni, tangFin, color, tipo);
        p0 = controlP0;
        p1 = controlP1;
        p2 = controlP2;
        p3 = controlP3;
    }

    private void CrearVisuales(Color colorRiel)
    {
        if (colorRiel.a <= 0.01f) colorRiel = new Color(0.22f, 0.24f, 0.28f);

        if (prefabSegmentoVia != null)
            CrearSegmentosPrefab(puntosCarrilIda, "Via_Ida");
        else
        {
            GameObject objIda = new GameObject("Riel_Principal");
            objIda.transform.SetParent(transform);
            LineRenderer lrIda = objIda.AddComponent<LineRenderer>();
            ConfigurarLR(lrIda, puntosCarrilIda, colorRiel);
        }

        if (tipoVia == TipoVia.ViaDoble)
        {
            if (prefabSegmentoVia != null)
                CrearSegmentosPrefab(puntosCarrilVuelta, "Via_Vuelta");
            else
            {
                GameObject objVuelta = new GameObject("Riel_Paralelo");
                objVuelta.transform.SetParent(transform);
                LineRenderer lrVuelta = objVuelta.AddComponent<LineRenderer>();
                ConfigurarLR(lrVuelta, puntosCarrilVuelta, colorRiel);
            }
        }

        CrearCatenaria();
    }

    // Lee las mallas del prefab de vía una sola vez y mide su largo real (sin depender del inspector).
    private void PrepararPiezasPrefab()
    {
        if (piezasPrefab != null) return;
        piezasPrefab = new List<PiezaMalla>();
        prefabLegible = true;

        Matrix4x4 raizInversa = prefabSegmentoVia.transform.worldToLocalMatrix;
        float minZ = float.MaxValue;
        float maxZ = float.MinValue;

        foreach (MeshFilter mf in prefabSegmentoVia.GetComponentsInChildren<MeshFilter>(true))
        {
            MeshRenderer mr = mf.GetComponent<MeshRenderer>();
            if (mf.sharedMesh == null || mr == null) continue;

            Matrix4x4 local = raizInversa * mf.transform.localToWorldMatrix;
            piezasPrefab.Add(new PiezaMalla { malla = mf.sharedMesh, materiales = mr.sharedMaterials, local = local });
            if (!mf.sharedMesh.isReadable) prefabLegible = false;

            Bounds b = mf.sharedMesh.bounds;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        Vector3 esquina = local.MultiplyPoint3x4(
                            b.center + Vector3.Scale(b.extents, new Vector3(sx, sy, sz)));
                        minZ = Mathf.Min(minZ, esquina.z);
                        maxZ = Mathf.Max(maxZ, esquina.z);
                    }
        }

        if (piezasPrefab.Count == 0) prefabLegible = false;

        float largo = maxZ - minZ;
        largoRealPrefab = (piezasPrefab.Count > 0 && largo > 0.01f)
            ? largo * Mathf.Abs(prefabSegmentoVia.transform.localScale.z)
            : largoPrefabSegmentoVia;
    }

    // Pone un módulo cada "largo real" metros a lo largo del carril. El modelo NO se achica:
    // solo se estira o encoge unos pocos % para cerrar justo en el final del tramo.
    private void CrearSegmentosPrefab(List<Vector3> puntos, string nombre)
    {
        PrepararPiezasPrefab();

        List<Vector3> linea = new List<Vector3>();
        List<float> acum = new List<float>();
        for (int i = 0; i < puntos.Count; i++)
        {
            Vector3 p = puntos[i];
            if (linea.Count > 0 && (p - linea[linea.Count - 1]).sqrMagnitude < 1e-8f) continue;
            acum.Add(linea.Count == 0 ? 0f : acum[acum.Count - 1] + Vector3.Distance(linea[linea.Count - 1], p));
            linea.Add(p);
        }
        if (linea.Count < 2) return;

        float total = acum[acum.Count - 1];
        float largo = Mathf.Max(0.25f, largoRealPrefab);
        int cantidad = Mathf.Max(1, Mathf.RoundToInt(total / largo));
        float paso = total / cantidad;

        Vector3 escalaBase = prefabSegmentoVia.transform.localScale;

        CarrilVia carril = new CarrilVia();
        carril.nombre = nombre;
        carril.escala = new Vector3(escalaBase.x, escalaBase.y, escalaBase.z * (paso / largo));

        for (int i = 0; i < cantidad; i++)
        {
            Vector3 a = PuntoEnLinea(linea, acum, i * paso);
            Vector3 b = PuntoEnLinea(linea, acum, (i + 1) * paso);
            Vector3 delta = b - a;
            if (delta.sqrMagnitude < 1e-8f) continue;

            carril.centros.Add((a + b) * 0.5f + Vector3.up * 0.21f);
            carril.rotaciones.Add(Quaternion.LookRotation(delta.normalized));
        }

        carrilesVia.Add(carril);
        ConstruirCarril(carril);
    }

    private void ConstruirCarril(CarrilVia carril)
    {
        foreach (GameObject o in carril.objetos)
            if (o != null) Destroy(o);
        carril.objetos.Clear();
        foreach (Mesh m in carril.mallas)
            if (m != null) Destroy(m);
        carril.mallas.Clear();

        PrepararPiezasPrefab();

        if (!prefabLegible)
        {
            // Sin Read/Write en el modelo no se pueden combinar mallas: una instancia por módulo.
            if (!avisoLecturaMostrado)
            {
                Debug.LogWarning("Activa Read/Write en el modelo de vía (pestaña Model) para combinar las mallas y mejorar el rendimiento.");
                avisoLecturaMostrado = true;
            }
            for (int i = 0; i < carril.centros.Count; i++)
            {
                if (carril.ocultos.Contains(i)) continue;
                GameObject g = Instantiate(prefabSegmentoVia, carril.centros[i], carril.rotaciones[i], transform);
                g.name = $"{carril.nombre}_{i}";
                g.transform.localScale = carril.escala;
                carril.objetos.Add(g);
            }
            return;
        }

        List<int> activos = new List<int>();
        for (int i = 0; i < carril.centros.Count; i++)
            if (!carril.ocultos.Contains(i)) activos.Add(i);

        int bloque = 0;
        for (int inicio = 0; inicio < activos.Count; inicio += ModulosPorBloque)
            CrearBloqueCombinado(carril, activos, inicio, Mathf.Min(inicio + ModulosPorBloque, activos.Count), bloque++);
    }

    private void CrearBloqueCombinado(CarrilVia carril, List<int> activos, int inicio, int fin, int numero)
    {
        Matrix4x4 aLocal = transform.worldToLocalMatrix;
        List<Material> materiales = new List<Material>();
        List<List<CombineInstance>> grupos = new List<List<CombineInstance>>();

        for (int k = inicio; k < fin; k++)
        {
            int i = activos[k];
            Matrix4x4 modulo = aLocal * Matrix4x4.TRS(carril.centros[i], carril.rotaciones[i], carril.escala);

            foreach (PiezaMalla pieza in piezasPrefab)
            {
                for (int s = 0; s < pieza.malla.subMeshCount; s++)
                {
                    Material mat = pieza.materiales.Length > 0
                        ? pieza.materiales[Mathf.Min(s, pieza.materiales.Length - 1)]
                        : null;
                    int g = materiales.IndexOf(mat);
                    if (g < 0)
                    {
                        materiales.Add(mat);
                        grupos.Add(new List<CombineInstance>());
                        g = materiales.Count - 1;
                    }

                    CombineInstance ci = new CombineInstance();
                    ci.mesh = pieza.malla;
                    ci.subMeshIndex = s;
                    ci.transform = modulo * pieza.local;
                    grupos[g].Add(ci);
                }
            }
        }

        if (materiales.Count == 0) return;

        // una malla por material y luego una sola malla final con un submesh por material
        CombineInstance[] partes = new CombineInstance[materiales.Count];
        for (int g = 0; g < grupos.Count; g++)
        {
            Mesh m = new Mesh();
            m.indexFormat = IndexFormat.UInt32;
            m.CombineMeshes(grupos[g].ToArray(), true, true);
            partes[g].mesh = m;
            partes[g].subMeshIndex = 0;
            partes[g].transform = Matrix4x4.identity;
        }

        Mesh final = new Mesh();
        final.name = $"{carril.nombre}_Bloque_{numero}";
        final.indexFormat = IndexFormat.UInt32;
        final.CombineMeshes(partes, false, false);
        for (int g = 0; g < partes.Length; g++) Destroy(partes[g].mesh);

        GameObject go = new GameObject(final.name);
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = final;
        go.AddComponent<MeshRenderer>().sharedMaterials = materiales.ToArray();

        carril.objetos.Add(go);
        carril.mallas.Add(final);
    }

    private static Vector3 PuntoEnLinea(List<Vector3> linea, List<float> acum, float d)
    {
        d = Mathf.Clamp(d, 0f, acum[acum.Count - 1]);
        int i = 1;
        while (i < acum.Count - 1 && acum[i] < d) i++;
        float t = Mathf.InverseLerp(acum[i - 1], acum[i], d);
        return Vector3.Lerp(linea[i - 1], linea[i], t);
    }

    private void OnDestroy()
    {
        foreach (CarrilVia c in carrilesVia)
            foreach (Mesh m in c.mallas)
                if (m != null) Destroy(m);

        GestorRedBloques gestor = FindFirstObjectByType<GestorRedBloques>();
        if (gestor == null || string.IsNullOrWhiteSpace(idRedBloques))
            return;

        gestor.EliminarTramo(ObtenerIdRedBloques());
        if (tipoVia == TipoVia.ViaDoble)
            gestor.EliminarTramo(ObtenerIdRedBloques(true));
    }

    public void OcultarVisualesBajoCruce(Vector3 centro, Vector3 direccion, float largo)
    {
        direccion.y = 0f;
        if (direccion.sqrMagnitude < 0.0001f)
            return;

        direccion.Normalize();
        float semilargo = largo * 0.5f;

        foreach (CarrilVia carril in carrilesVia)
        {
            bool cambio = false;
            for (int i = 0; i < carril.centros.Count; i++)
            {
                if (carril.ocultos.Contains(i)) continue;
                Vector3 diferencia = carril.centros[i] - centro;
                diferencia.y = 0f;
                if (Mathf.Abs(Vector3.Dot(diferencia, direccion)) < semilargo)
                {
                    carril.ocultos.Add(i);
                    cambio = true;
                }
            }
            if (cambio) ConstruirCarril(carril);
        }

        foreach (GameObject poste in postesCatenaria)
        {
            if (poste == null) continue;
            Vector3 diferencia = poste.transform.position - centro;
            diferencia.y = 0f;
            if (Mathf.Abs(Vector3.Dot(diferencia, direccion)) < semilargo)
                poste.SetActive(false);
        }
    }

    private void CrearCatenaria()
    {
        if (puntosCentro.Count < 2) return;

        List<Vector3> posicionesPostes = ObtenerPuntosCadaDistancia(puntosCentro, distanciaPostesCatenaria);
        List<Vector3> direccionesPostes = new List<Vector3>(posicionesPostes.Count);
        for (int i = 0; i < posicionesPostes.Count; i++)
        {
            Vector3 posicion = posicionesPostes[i];
            Vector3 direccion = DireccionEnPunto(puntosCentro, posicion);
            direccion.y = 0f;
            if (direccion.sqrMagnitude < 0.0001f)
                direccion = Vector3.forward;
            direccion.Normalize();

            posicion.y = ConfiguracionEscala.AlturaRielSobreSuelo;

            posicionesPostes[i] = posicion;
            direccionesPostes.Add(direccion);
        }

        if (prefabPosteCatenaria != null)
        {
            float mediaAnchuraPoste = ObtenerMediaAnchuraLocalPoste(prefabPosteCatenaria);
            float distanciaExterior = (tipoVia == TipoVia.ViaDoble
                ? separacionCarriles * 0.5f
                : 0f) + margenExteriorPostes;
            float escalaAncho = distanciaExterior / mediaAnchuraPoste;
            Vector3 escalaPrefab = prefabPosteCatenaria.transform.localScale;

            for (int i = 0; i < posicionesPostes.Count; i++)
            {
                Vector3 posicionBase = posicionesPostes[i];
                Vector3 direccion = direccionesPostes[i];
                Vector3 derecha = Vector3.Cross(Vector3.up, direccion).normalized;

                // El mástil del prefab está en +X local y el brazo se extiende hacia el origen.
                Quaternion rotacionDerecha = Quaternion.LookRotation(
                    Vector3.Cross(derecha, Vector3.up),
                    Vector3.up);
                GameObject poste = Instantiate(prefabPosteCatenaria, posicionBase, rotacionDerecha, transform);
                poste.transform.localScale = new Vector3(
                    escalaAncho,
                    escalaPrefab.y,
                    escalaPrefab.z);
                postesCatenaria.Add(poste);

                if (tipoVia == TipoVia.ViaDoble)
                {
                    Quaternion rotacionIzquierda = Quaternion.LookRotation(
                        Vector3.Cross(-derecha, Vector3.up),
                        Vector3.up);
                    GameObject posteIzq = Instantiate(prefabPosteCatenaria, posicionBase, rotacionIzquierda, transform);
                    posteIzq.transform.localScale = new Vector3(
                        escalaAncho,
                        escalaPrefab.y,
                        escalaPrefab.z);
                    postesCatenaria.Add(posteIzq);
                }
            }
        }

        if (posicionesPostes.Count < 2) return;

        if (tipoVia == TipoVia.ViaDoble)
        {
            CrearCableCatenaria(
                ObtenerPuntosCadaDistancia(puntosCarrilIda, distanciaPostesCatenaria),
                "Cable_Catenaria_Ida");
            CrearCableCatenaria(
                ObtenerPuntosCadaDistancia(puntosCarrilVuelta, distanciaPostesCatenaria),
                "Cable_Catenaria_Vuelta");
        }
        else
        {
            CrearCableCatenaria(posicionesPostes, "Cable_Catenaria");
        }
    }

    private void CrearCableCatenaria(List<Vector3> puntos, string nombre)
    {
        if (puntos == null || puntos.Count < 2)
            return;

        GameObject objetoCable = new GameObject(nombre);
        objetoCable.transform.SetParent(transform);
        LineRenderer cable = objetoCable.AddComponent<LineRenderer>();
        cable.useWorldSpace = true;
        cable.startWidth = grosorCableCatenaria;
        cable.endWidth = grosorCableCatenaria;
        cable.positionCount = puntos.Count;
        cable.sharedMaterial = materialCableCatenaria != null
            ? materialCableCatenaria
            : MaterialLineaCompartido;

        for (int i = 0; i < puntos.Count; i++)
            cable.SetPosition(i, new Vector3(
                puntos[i].x,
                alturaCableCatenaria,
                puntos[i].z));
    }

    private static float ObtenerMediaAnchuraLocalPoste(GameObject prefab)
    {
        float maximoX = 0f;
        Matrix4x4 raizInversa = prefab.transform.worldToLocalMatrix;
        MeshFilter[] filtros = prefab.GetComponentsInChildren<MeshFilter>(true);
        foreach (MeshFilter filtro in filtros)
        {
            if (filtro.sharedMesh == null)
                continue;

            Matrix4x4 local = raizInversa * filtro.transform.localToWorldMatrix;
            Bounds bounds = filtro.sharedMesh.bounds;
            for (int x = -1; x <= 1; x += 2)
            {
                for (int y = -1; y <= 1; y += 2)
                {
                    for (int z = -1; z <= 1; z += 2)
                    {
                        Vector3 esquina = bounds.center +
                            Vector3.Scale(bounds.extents, new Vector3(x, y, z));
                        maximoX = Mathf.Max(maximoX, Mathf.Abs(local.MultiplyPoint3x4(esquina).x));
                    }
                }
            }
        }

        if (maximoX <= 0.0001f)
        {
            foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
            {
                Bounds bounds = renderer.bounds;
                for (int x = -1; x <= 1; x += 2)
                {
                    for (int y = -1; y <= 1; y += 2)
                    {
                        for (int z = -1; z <= 1; z += 2)
                        {
                            Vector3 esquina = bounds.center +
                                Vector3.Scale(bounds.extents, new Vector3(x, y, z));
                            maximoX = Mathf.Max(
                                maximoX,
                                Mathf.Abs(raizInversa.MultiplyPoint3x4(esquina).x));
                        }
                    }
                }
            }
        }

        return Mathf.Max(0.01f, maximoX);
    }

    private List<Vector3> ObtenerPuntosCadaDistancia(List<Vector3> puntos, float separacion)
    {
        List<Vector3> resultado = new List<Vector3> { puntos[0] };
        float acumulada = 0f;
        float siguiente = separacion;

        for (int i = 0; i < puntos.Count - 1; i++)
        {
            Vector3 inicio = puntos[i];
            Vector3 fin = puntos[i + 1];
            float longitud = Vector3.Distance(inicio, fin);
            if (longitud <= 0.0001f) continue;

            while (acumulada + longitud >= siguiente)
            {
                resultado.Add(Vector3.Lerp(inicio, fin, (siguiente - acumulada) / longitud));
                siguiente += separacion;
            }
            acumulada += longitud;
        }

        Vector3 ultimo = puntos[puntos.Count - 1];
        if (Vector3.Distance(resultado[resultado.Count - 1], ultimo) > 0.1f)
            resultado.Add(ultimo);
        return resultado;
    }

    private Vector3 DireccionEnPunto(List<Vector3> puntos, Vector3 posicion)
    {
        int indiceMasCercano = 0;
        float distanciaMinima = float.MaxValue;
        for (int i = 0; i < puntos.Count - 1; i++)
        {
            float distancia = Vector3.SqrMagnitude(puntos[i] - posicion);
            if (distancia < distanciaMinima)
            {
                distanciaMinima = distancia;
                indiceMasCercano = i;
            }
        }

        return (puntos[indiceMasCercano + 1] - puntos[indiceMasCercano]).normalized;
    }

    private void ConfigurarLR(LineRenderer lr, List<Vector3> pts, Color color)
    {
        lr.startWidth = ConfiguracionEscala.AnchoRiel;
        lr.endWidth = ConfiguracionEscala.AnchoRiel;
        lr.sharedMaterial = MaterialLineaCompartido;
        lr.startColor = color;
        lr.endColor = color;
        lr.positionCount = pts.Count;
        for (int i = 0; i < pts.Count; i++)
            lr.SetPosition(i, pts[i]);
    }

    public Vector3 EvaluarBezier(float t)
    {
        float u = 1f - t;
        return (u * u * u * p0) +
               (3f * u * u * t * p1) +
               (3f * u * t * t * p2) +
               (t * t * t * p3);
    }

    public float ObtenerRadioEnPunto(Vector3 posMundo)
    {
        int muestras = Mathf.Max(64, puntosCentro.Count - 1);
        float mejorT = 0f;
        float mejorDistancia = float.MaxValue;

        for (int i = 0; i <= muestras; i++)
        {
            float t = i / (float)muestras;
            float distancia = DistanciaHorizontalCuadrada(EvaluarBezier(t), posMundo);
            if (distancia < mejorDistancia)
            {
                mejorDistancia = distancia;
                mejorT = t;
            }
        }

        float paso = 1f / muestras;
        float inferior = Mathf.Max(0f, mejorT - paso);
        float superior = Mathf.Min(1f, mejorT + paso);
        for (int i = 0; i < 12; i++)
        {
            float t1 = inferior + (superior - inferior) / 3f;
            float t2 = superior - (superior - inferior) / 3f;
            if (DistanciaHorizontalCuadrada(EvaluarBezier(t1), posMundo) <
                DistanciaHorizontalCuadrada(EvaluarBezier(t2), posMundo))
                superior = t2;
            else
                inferior = t1;
        }

        return ObtenerRadioEnParametro(p0, p1, p2, p3, (inferior + superior) * 0.5f);
    }

    public static int ObtenerResolucionMuestreo(Vector3 controlP0, Vector3 controlP1, Vector3 controlP2, Vector3 controlP3)
    {
        float longitudEstimada =
            Vector3.Distance(controlP0, controlP1) +
            Vector3.Distance(controlP1, controlP2) +
            Vector3.Distance(controlP2, controlP3);
        return Mathf.Max(23, Mathf.CeilToInt(longitudEstimada / 1.5f));
    }

    public static float CalcularRadioCurvaturaMinimo(Vector3 controlP0, Vector3 controlP1, Vector3 controlP2, Vector3 controlP3)
    {
        int segmentos = ObtenerResolucionMuestreo(controlP0, controlP1, controlP2, controlP3);
        float radioMinimo = float.MaxValue;

        for (int i = 0; i <= segmentos; i++)
        {
            float radio = ObtenerRadioEnParametro(
                controlP0, controlP1, controlP2, controlP3, i / (float)segmentos);
            if (radio < radioMinimo)
                radioMinimo = radio;
        }

        return radioMinimo;
    }

    private static float ObtenerRadioEnParametro(
        Vector3 controlP0,
        Vector3 controlP1,
        Vector3 controlP2,
        Vector3 controlP3,
        float t)
    {
        float u = 1f - t;
        Vector3 velocidad =
            3f * u * u * (controlP1 - controlP0) +
            6f * u * t * (controlP2 - controlP1) +
            3f * t * t * (controlP3 - controlP2);
        Vector3 aceleracion =
            6f * u * (controlP2 - 2f * controlP1 + controlP0) +
            6f * t * (controlP3 - 2f * controlP2 + controlP1);
        velocidad.y = 0f;
        aceleracion.y = 0f;
        float rapidez = velocidad.magnitude;
        float productoCruz = Vector3.Cross(velocidad, aceleracion).magnitude;

        if (rapidez <= 0.000001f || productoCruz <= 0.000001f)
            return float.MaxValue;

        return rapidez * rapidez * rapidez / productoCruz;
    }

    private static float DistanciaHorizontalCuadrada(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x;
        float dz = a.z - b.z;
        return dx * dx + dz * dz;
    }

    public bool ObtenerPuntoMasCercano(Vector3 posMundo, float radioMax, out Vector3 puntoExacto, out Vector3 direccion)
    {
        return ObtenerProyeccionMasCercana(
            puntosCentro,
            posMundo,
            radioMax,
            out puntoExacto,
            out direccion,
            out _);
    }

    public static bool ObtenerProyeccionMasCercana(
        List<Vector3> puntos,
        Vector3 posMundo,
        float radioMax,
        out Vector3 puntoExacto,
        out Vector3 direccion,
        out float distanciaDesdeInicio)
    {
        puntoExacto = Vector3.zero;
        direccion = Vector3.forward;
        distanciaDesdeInicio = 0f;
        if (puntos == null || puntos.Count < 2 || radioMax < 0f)
            return false;

        float mejorDistanciaCuadrada = radioMax * radioMax;
        float distanciaAcumulada = 0f;
        bool encontrado = false;
        for (int i = 1; i < puntos.Count; i++)
        {
            Vector3 inicio = puntos[i - 1];
            Vector3 delta = puntos[i] - inicio;
            Vector2 inicioPlano = new Vector2(inicio.x, inicio.z);
            Vector2 deltaPlano = new Vector2(delta.x, delta.z);
            float longitudCuadradaPlano = deltaPlano.sqrMagnitude;
            if (longitudCuadradaPlano <= 0.000001f)
            {
                distanciaAcumulada += delta.magnitude;
                continue;
            }

            float proporcion = Mathf.Clamp01(Vector2.Dot(
                new Vector2(posMundo.x, posMundo.z) - inicioPlano,
                deltaPlano) / longitudCuadradaPlano);
            Vector3 proyeccion = inicio + delta * proporcion;
            float distanciaCuadrada = DistanciaHorizontalCuadrada(posMundo, proyeccion);
            if (distanciaCuadrada < mejorDistanciaCuadrada)
            {
                mejorDistanciaCuadrada = distanciaCuadrada;
                puntoExacto = proyeccion;
                direccion = delta.normalized;
                distanciaDesdeInicio = distanciaAcumulada + delta.magnitude * proporcion;
                encontrado = true;
            }

            distanciaAcumulada += delta.magnitude;
        }

        return encontrado;
    }
}
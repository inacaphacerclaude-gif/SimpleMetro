using System;
using System.Collections.Generic;
using UnityEngine;

public class ConstructorVias : MonoBehaviour
{
    [Header("Tipo de Vía a Construir")]
    public TipoVia tipoViaSeleccionada = TipoVia.ViaSimple;

    [Header("Parámetros de Ingeniería Ferroviaria")]
    public float radioMinimoCurva = ConfiguracionEscala.RadioMinimoCurvaVia;
    public float longitudMinimaTramo = 4f;
    public int resolucionCurva = 28;
    public float anchoComprobacionVia = 1.4f;

    [Header("Economía y Visual")]
    public float costoPorMetroSimple = 150f;
    public float costoPorMetroDoble = 280f;
    public Color colorRielConstruido = new Color(0.22f, 0.22f, 0.25f);
    public Color colorPreviewValido = new Color(0.1f, 0.9f, 0.2f, 0.85f);
    public Color colorPreviewInvalido = new Color(0.95f, 0.15f, 0.15f, 0.85f);

    [Header("Modelos 3D de Vía y Catenaria")]
    [SerializeField] private GameObject prefabSegmentoVia;
    [SerializeField] private GameObject prefabPosteCatenaria;
    [SerializeField] private Material materialCableCatenaria;
    [SerializeField] private float grosorCableCatenaria = 0.025f;
    [SerializeField] private float largoPrefabSegmentoVia = 10f;
    [SerializeField] private float separacionPostesCatenaria = 25f;
    [SerializeField] private float alturaCableCatenaria = 4.5f;
    [SerializeField, Min(2.2f)] private float margenExteriorPostes = 2.2f;

    [Header("Red de bloques")]
    [SerializeField] private GestorRedBloques gestorRedBloques;
    [SerializeField, Min(0f)] private float velocidadMaximaViaMs =
        ConfiguracionEscala.VelocidadMaximaEstandar;
    [SerializeField] private bool viaElectrificada = true;

    public List<TramoVia> todosLosTramos = new List<TramoVia>();
    public List<DesvioVia> todosLosDesvios = new List<DesvioVia>();

    private bool construyendo = false;
    private Vector3 puntoAncla;
    private Vector3 tangenteAncla;
    private Vector3 controlP0Preview;
    private Vector3 controlP1Preview;
    private Vector3 controlP2Preview;
    private Vector3 controlP3Preview;
    private bool tieneTangentePrevia = false;
    private TramoVia tramoAnclaOrigen;
    private bool ancladoEnFinDeTramo = true;

    private LineRenderer previewLR;
    private List<Vector3> puntosPreviewActual = new List<Vector3>();
    private Vector3 tangenteFinPreview;
    private bool tramoActualEsValido = false;
    private string motivoInvalidez = "";
    private float longitudPreviewActual;
    private const float LongitudMaximaTramo = 3000f;

    private TramoVia tramoSnapDestino;
    private bool snapEnInicioDestino = true;

    public bool EstaConstruyendo => construyendo;
    public GestorRedBloques GestorRedBloquesActual => ResolverGestorRedBloques();

    public void ConfigurarRecursosVisuales(TramoVia tramo)
    {
        if (tramo == null)
        {
            Debug.LogError("No se pueden configurar los recursos visuales de un tramo nulo.", this);
            return;
        }

        tramo.ConfigurarRecursosVisuales(
            prefabSegmentoVia,
            prefabPosteCatenaria,
            materialCableCatenaria,
            grosorCableCatenaria,
            largoPrefabSegmentoVia,
            separacionPostesCatenaria,
            alturaCableCatenaria,
            margenExteriorPostes);
    }

    public bool RegistrarTramoEnRed(TramoVia tramo)
    {
        if (tramo == null)
        {
            Debug.LogError("No se puede registrar un tramo nulo en la red de bloques.", this);
            return false;
        }

        tramo.ConfigurarRedBloques(velocidadMaximaViaMs, viaElectrificada);
        if (!RegistrarGeometriaTramo(tramo))
            return false;

        ConectarExtremosRegistrados(tramo);
        return true;
    }

    public bool RegistrarDesvioEnRed(
        TramoVia tramoOriginal,
        bool carrilVuelta,
        TramoVia tramoRamal,
        Vector3 puntoEnganche,
        float velocidadMaximaDesvioMs)
    {
        if (tramoOriginal == null || tramoRamal == null)
        {
            Debug.LogError("No se puede registrar un desvío sin ambos tramos.", this);
            return false;
        }

        if (!AsegurarGeometriaRegistrada(tramoOriginal))
            return false;

        tramoRamal.ConfigurarRedBloques(
            Mathf.Min(tramoOriginal.VelocidadMaximaMs, velocidadMaximaDesvioMs),
            tramoOriginal.Electrificado);
        if (!RegistrarGeometriaTramo(tramoRamal))
            return false;

        GestorRedBloques gestor = ResolverGestorRedBloques();
        string idOriginal = tramoOriginal.ObtenerIdRedBloques(carrilVuelta);
        string idRamal = tramoRamal.ObtenerIdRedBloques();
        if (!gestor.ConectarTramoEnPunto(idOriginal, puntoEnganche, idRamal))
        {
            gestor.EliminarTramo(idRamal);
            Debug.LogError("No se pudo conectar el ramal al punto proyectado de la vía principal.", this);
            return false;
        }

        BloqueVia bloqueOriginal = gestor.ObtenerBloqueMasCercano(idOriginal, puntoEnganche);
        BloqueVia bloqueRamal = gestor.ObtenerBloque(idRamal + "_B00");
        if (bloqueOriginal == null || bloqueRamal == null)
        {
            gestor.EliminarTramo(idRamal);
            Debug.LogError("No se pudieron resolver los bloques de la conexión del desvío.", this);
            return false;
        }

        gestor.VincularBloquesExcluyentes(bloqueOriginal.Id, bloqueRamal.Id);
        List<Vector3> conexionInterior = new List<Vector3> { puntoEnganche };
        for (int i = 0; i < tramoRamal.puntosCarrilIda.Count; i++)
        {
            Vector3 punto = tramoRamal.puntosCarrilIda[i];
            if (Vector3.Distance(conexionInterior[conexionInterior.Count - 1], punto) > 0.001f)
                conexionInterior.Add(punto);
        }
        tramoOriginal.RegistrarConexionInterior(
            tramoRamal,
            puntoEnganche,
            conexionInterior[conexionInterior.Count - 1],
            new List<Vector3>(conexionInterior));
        List<Vector3> conexionInvertida = new List<Vector3>(conexionInterior);
        conexionInvertida.Reverse();
        tramoRamal.RegistrarConexionInterior(
            tramoOriginal,
            conexionInterior[0],
            conexionInterior[conexionInterior.Count - 1],
            conexionInvertida);
        return true;
    }

    public bool VincularCruceEnRed(TramoVia tramo, CruceX cruce)
    {
        if (tramo == null || tramo.tipoVia != TipoVia.ViaDoble || cruce == null ||
            !cruce.TieneAnclajes)
        {
            Debug.LogError("El cruce debe tener anclajes y estar asociado a una vía doble registrada.", this);
            return false;
        }

        if (!AsegurarGeometriaRegistrada(tramo))
            return false;

        GestorRedBloques gestor = ResolverGestorRedBloques();
        List<string> idsNucleo = new List<string>();
        for (int carrilOrigen = 1; carrilOrigen <= 2; carrilOrigen++)
        {
            for (int carrilDestino = 1; carrilDestino <= 2; carrilDestino++)
            {
                List<Vector3> ruta = cruce.ObtenerRuta(carrilOrigen, carrilDestino);
                if (ruta.Count < 2)
                    return false;

                string idRuta = $"{cruce.IdRedBloques}_R{carrilOrigen}{carrilDestino}";
                if (!gestor.BloquesPorTramo.ContainsKey(idRuta))
                {
                    gestor.RegistrarTramo(
                        idRuta,
                        ruta,
                        tramo.VelocidadMaximaMs,
                        tramo.Electrificado,
                        true,
                        esCruceX: true);
                }

                string idCarrilOrigen = ObtenerIdCarrilMasCercano(tramo, ruta[0]);
                string idCarrilDestino = ObtenerIdCarrilMasCercano(tramo, ruta[ruta.Count - 1]);
                if (!gestor.ConectarTramoEnPunto(idCarrilOrigen, ruta[0], idRuta) ||
                    !gestor.ConectarTramoEnPunto(
                        idCarrilDestino,
                        ruta[ruta.Count - 1],
                        idRuta,
                        true))
                {
                    Debug.LogError($"No se pudo conectar la ruta {idRuta} con los carriles del cruce.", this);
                    return false;
                }

                idsNucleo.AddRange(gestor.BloquesPorTramo[idRuta]);
                tramo.RegistrarConexionInterior(
                    tramo,
                    ruta[0],
                    ruta[ruta.Count - 1],
                    ruta);
            }
        }

        gestor.VincularBloquesExcluyentesEnGrupo(idsNucleo);
        return true;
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

    void Awake()
    {
        ResolverGestorRedBloques();

        GameObject objPrev = new GameObject("PreviewVia");
        objPrev.transform.SetParent(transform);
        previewLR = objPrev.AddComponent<LineRenderer>();
        previewLR.startWidth = 0.5f;
        previewLR.endWidth = 0.5f;
        previewLR.sharedMaterial = TramoVia.MaterialLineaCompartido;
        previewLR.enabled = false;

        if (prefabSegmentoVia == null)
            Debug.LogWarning("No hay prefabSegmentoVia asignado; se usarán LineRenderers como respaldo visual.");
    }

    private void OnEnable()
    {
        ResolverGestorRedBloques();
    }

    public void AlternarTipoVia()
    {
        tipoViaSeleccionada = tipoViaSeleccionada == TipoVia.ViaSimple ? TipoVia.ViaDoble : TipoVia.ViaSimple;
    }

    public void ActualizarPreview(Vector3 puntoCursorSuelo, float presupuestoActual)
    {
        if (!construyendo)
        {
            previewLR.enabled = false;
            longitudPreviewActual = 0f;
            tramoActualEsValido = false;
            return;
        }

        Vector3 destino = new Vector3(puntoCursorSuelo.x, ConfiguracionEscala.AlturaRielSobreSuelo, puntoCursorSuelo.z);
        destino = AplicarSnapExtremos(destino, out Vector3 tangenteObjetivo, out bool hizoSnapDestino, out tramoSnapDestino, out snapEnInicioDestino);

        Vector3 vectorCuerda = destino - puntoAncla;
        float distancia = vectorCuerda.magnitude;

        if (distancia < 0.5f)
        {
            previewLR.enabled = false;
            longitudPreviewActual = distancia;
            tramoActualEsValido = false;
            motivoInvalidez = "";
            return;
        }

        previewLR.enabled = true;
        previewLR.startWidth = tipoViaSeleccionada == TipoVia.ViaDoble ? 1.1f : 0.5f;
        previewLR.endWidth = previewLR.startWidth;
        puntosPreviewActual.Clear();

        // 1. Tangente de salida (P0 -> P1)
        Vector3 dirSalida = tieneTangentePrevia ? tangenteAncla.normalized : vectorCuerda.normalized;

        // 2. Tangente de llegada (P2 -> P3): si hace snap con una vía existente, debe entrar alineado con ella
        Vector3 dirLlegada = hizoSnapDestino
            ? tangenteObjetivo.normalized
            : (tieneTangentePrevia ? Vector3.Reflect(-dirSalida, Vector3.Cross(Vector3.up, vectorCuerda.normalized)).normalized : vectorCuerda.normalized);

        if (!hizoSnapDestino && !tieneTangentePrevia)
            dirLlegada = vectorCuerda.normalized;
        else if (!hizoSnapDestino)
            dirLlegada = (2f * vectorCuerda.normalized - dirSalida).normalized;

        // 3. Curva Bézier Cúbica (P0, P1, P2, P3) para garantizar empalmes tangenciales suaves en ambos extremos
        float factorControl = distancia * 0.4f;
        Vector3 p0 = puntoAncla;
        Vector3 p1 = p0 + dirSalida * factorControl;
        Vector3 p3 = destino;
        Vector3 p2 = p3 - dirLlegada * factorControl;
        controlP0Preview = p0;
        controlP1Preview = p1;
        controlP2Preview = p2;
        controlP3Preview = p3;

        int segmentosCurva = Mathf.Max(
            Mathf.Max(23, resolucionCurva),
            TramoVia.ObtenerResolucionMuestreo(p0, p1, p2, p3));

        for (int i = 0; i <= segmentosCurva; i++)
        {
            float t = i / (float)segmentosCurva;
            Vector3 punto = CalcularPuntoBezierCubico(p0, p1, p2, p3, t);
            punto.y = ConfiguracionEscala.AlturaRielSobreSuelo;
            puntosPreviewActual.Add(punto);
        }

        longitudPreviewActual = CalcularLongitudPuntos(puntosPreviewActual);
        tangenteFinPreview = (puntosPreviewActual[puntosPreviewActual.Count - 1] - puntosPreviewActual[puntosPreviewActual.Count - 2]).normalized;

        // 4. Validar curvatura tanto en la salida como en el empalme de llegada
        tramoActualEsValido = ValidarCurva(
            distancia, dirSalida, dirLlegada, vectorCuerda.normalized, hizoSnapDestino,
            presupuestoActual, p0, p1, p2, p3, out motivoInvalidez);

        Color colorAplicar = tramoActualEsValido ? colorPreviewValido : colorPreviewInvalido;
        previewLR.positionCount = puntosPreviewActual.Count;
        previewLR.SetPositions(puntosPreviewActual.ToArray());
        previewLR.startColor = colorAplicar;
        previewLR.endColor = colorAplicar;
    }

    private bool ValidarCurva(
        float distancia,
        Vector3 dirSalida,
        Vector3 dirLlegada,
        Vector3 dirCuerda,
        bool hizoSnapDestino,
        float presupuesto,
        Vector3 p0,
        Vector3 p1,
        Vector3 p2,
        Vector3 p3,
        out string motivo)
    {
        if (distancia < longitudMinimaTramo) { motivo = "Tramo demasiado corto"; return false; }
        if (longitudPreviewActual > LongitudMaximaTramo)
        {
            motivo = $"Tramo demasiado largo ({longitudPreviewActual:F1}m > {LongitudMaximaTramo:F0}m)";
            return false;
        }

        // Validar ángulo de salida
        float anguloSalida = Vector3.Angle(dirSalida, dirCuerda);
        if (anguloSalida > 80f) { motivo = $"Curva de salida muy cerrada ({anguloSalida:F0}°)"; return false; }

        // Validar ángulo de empalme al cerrar círculo o conectar con otra vía
        if (hizoSnapDestino)
        {
            float anguloEmpalme = Vector3.Angle(dirCuerda, dirLlegada);
            float anguloTotalGiro = Vector3.Angle(dirSalida, dirLlegada);

            if (anguloEmpalme > 80f || anguloTotalGiro > 135f)
            {
                motivo = $"Ángulo de cierre inválido ({Mathf.Max(anguloEmpalme, anguloTotalGiro):F0}°)";
                return false;
            }
        }

        // Calcular radio mínimo real a lo largo de los segmentos muestreados de la curva
        float radioMinimoDetectado = TramoVia.CalcularRadioCurvaturaMinimo(p0, p1, p2, p3);
        float radioMinimoRequerido = Mathf.Max(radioMinimoCurva, ConfiguracionEscala.RadioMinimoCurvaVia);
        if (radioMinimoDetectado < radioMinimoRequerido)
        {
            motivo = $"Radio muy cerrado ({radioMinimoDetectado:F1}m < {radioMinimoRequerido:F1}m)";
            return false;
        }

        float tarifa = tipoViaSeleccionada == TipoVia.ViaDoble ? costoPorMetroDoble : costoPorMetroSimple;
        float costo = CalcularLongitudPuntos(puntosPreviewActual) * tarifa;
        if (presupuesto < costo) { motivo = $"Presupuesto insuficiente (${costo:N0})"; return false; }

        for (int i = 2; i < puntosPreviewActual.Count - 2; i++)
        {
            Vector3 p = puntosPreviewActual[i];
            foreach (var tramoExistente in todosLosTramos)
            {
                foreach (var pExistente in tramoExistente.puntosCurva)
                {
                    float dx = p.x - pExistente.x;
                    float dz = p.z - pExistente.z;
                    if (dx * dx + dz * dz < anchoComprobacionVia * anchoComprobacionVia)
                    {
                        motivo = "Superposición con vía existente";
                        return false;
                    }
                }
            }
        }

        motivo = "";
        return true;
    }

    public void IntentarClickConstruccion(Vector3 puntoCursorSuelo, ref float presupuesto)
    {
        Vector3 puntoSuelo = new Vector3(puntoCursorSuelo.x, ConfiguracionEscala.AlturaRielSobreSuelo, puntoCursorSuelo.z);

        if (!construyendo)
        {
            puntoAncla = AplicarSnapExtremos(puntoSuelo, out Vector3 tangSnap, out bool hizoSnap, out tramoAnclaOrigen, out bool snapEnInicio);
            ancladoEnFinDeTramo = !snapEnInicio;
            tieneTangentePrevia = hizoSnap;
            tangenteAncla = tangSnap;
            construyendo = true;
            return;
        }

        if (!tramoActualEsValido)
        {
            Debug.LogWarning($"Bloqueado: {motivoInvalidez}");
            return;
        }

        float tarifa = tipoViaSeleccionada == TipoVia.ViaDoble ? costoPorMetroDoble : costoPorMetroSimple;
        presupuesto -= CalcularLongitudPuntos(puntosPreviewActual) * tarifa;

        GameObject objTramo = new GameObject($"Tramo_{tipoViaSeleccionada}_{todosLosTramos.Count + 1}");
        objTramo.transform.SetParent(transform);
        TramoVia nuevoTramo = objTramo.AddComponent<TramoVia>();
        ConfigurarRecursosVisuales(nuevoTramo);
        Vector3 tangIni = (puntosPreviewActual[1] - puntosPreviewActual[0]).normalized;
        nuevoTramo.Inicializar(
            puntosPreviewActual, tangIni, tangenteFinPreview, colorRielConstruido, tipoViaSeleccionada,
            controlP0Preview, controlP1Preview, controlP2Preview, controlP3Preview);
        LimpiarPostesSobreVias(nuevoTramo);
        todosLosTramos.Add(nuevoTramo);

        if (tramoAnclaOrigen != null)
        {
            nuevoTramo.tramosConectadosInicio.Add(tramoAnclaOrigen);
            if (ancladoEnFinDeTramo) tramoAnclaOrigen.tramosConectadosFin.Add(nuevoTramo);
            else tramoAnclaOrigen.tramosConectadosInicio.Add(nuevoTramo);
        }
        if (tramoSnapDestino != null)
        {
            nuevoTramo.tramosConectadosFin.Add(tramoSnapDestino);
            if (snapEnInicioDestino) tramoSnapDestino.tramosConectadosInicio.Add(nuevoTramo);
            else tramoSnapDestino.tramosConectadosFin.Add(nuevoTramo);
        }

        if (!RegistrarTramoEnRed(nuevoTramo))
            Debug.LogError($"El tramo {nuevoTramo.name} quedó sin registro en la red de bloques.", nuevoTramo);

        // Si cerró contra una vía existente, soltar automáticamente el trazado
        if (tramoSnapDestino != null)
        {
            CancelarConstruccion();
            return;
        }

        puntoAncla = puntosPreviewActual[puntosPreviewActual.Count - 1];
        tangenteAncla = tangenteFinPreview;
        tieneTangentePrevia = true;
        tramoAnclaOrigen = nuevoTramo;
        ancladoEnFinDeTramo = true;
    }

    public void LimpiarPostesSobreVias(TramoVia tramoEvaluado)
    {
        if (tramoEvaluado == null)
            return;

        const float distanciaMinimaCarrilMetros = 1.35f;
        float distanciaMinimaCuadrada = distanciaMinimaCarrilMetros * distanciaMinimaCarrilMetros;
        string prefijoPoste = prefabPosteCatenaria != null ? prefabPosteCatenaria.name : null;

        List<Transform> hijos = new List<Transform>();
        tramoEvaluado.GetComponentsInChildren(true, hijos);

        for (int i = 0; i < hijos.Count; i++)
        {
            Transform candidato = hijos[i];
            if (candidato == null || candidato == tramoEvaluado.transform)
                continue;

            bool esPoste = (!string.IsNullOrEmpty(prefijoPoste) &&
                            candidato.name.StartsWith(prefijoPoste, StringComparison.OrdinalIgnoreCase)) ||
                           candidato.name.IndexOf("poste", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!esPoste)
                continue;

            if (PosteInvadeOtraVia(candidato, tramoEvaluado, distanciaMinimaCuadrada))
                Destroy(candidato.gameObject);
        }
    }

    private bool PosteInvadeOtraVia(
        Transform raizPoste,
        TramoVia tramoPropio,
        float distanciaMinimaCuadrada)
    {
        if (PuntoInvadeOtroTramo(raizPoste.position, tramoPropio, distanciaMinimaCuadrada))
            return true;

        for (int i = 0; i < raizPoste.childCount; i++)
        {
            Transform subPieza = raizPoste.GetChild(i);
            if (subPieza != null &&
                PuntoInvadeOtroTramo(subPieza.position, tramoPropio, distanciaMinimaCuadrada))
                return true;
        }

        return false;
    }

    private bool PuntoInvadeOtroTramo(
        Vector3 posicionPoste,
        TramoVia tramoPropio,
        float distanciaMinimaCuadrada)
    {
        for (int i = 0; i < todosLosTramos.Count; i++)
        {
            TramoVia otroTramo = todosLosTramos[i];
            if (otroTramo == null || otroTramo == tramoPropio)
                continue;

            if (PuntoInvadeTramo(posicionPoste, otroTramo, distanciaMinimaCuadrada))
                return true;
        }

        return false;
    }

    private static bool PuntoInvadeTramo(
        Vector3 punto,
        TramoVia tramo,
        float distanciaMinimaCuadrada)
    {
        if (tramo == null)
            return false;

        return DistanciaPlanoCuadradaAPolilinea(punto, tramo.puntosCarrilIda) < distanciaMinimaCuadrada ||
               DistanciaPlanoCuadradaAPolilinea(punto, tramo.puntosCarrilVuelta) < distanciaMinimaCuadrada;
    }

    private static float DistanciaPlanoCuadradaAPolilinea(
        Vector3 punto,
        List<Vector3> polilinea)
    {
        if (polilinea == null || polilinea.Count == 0)
            return float.PositiveInfinity;

        Vector2 puntoPlano = new Vector2(punto.x, punto.z);
        if (polilinea.Count == 1)
            return (puntoPlano - new Vector2(polilinea[0].x, polilinea[0].z)).sqrMagnitude;

        float distanciaMinima = float.PositiveInfinity;
        for (int i = 0; i < polilinea.Count - 1; i++)
        {
            Vector2 inicio = new Vector2(polilinea[i].x, polilinea[i].z);
            Vector2 delta = new Vector2(
                polilinea[i + 1].x - polilinea[i].x,
                polilinea[i + 1].z - polilinea[i].z);
            float longitudCuadrada = delta.sqrMagnitude;
            float proporcion = longitudCuadrada > 0f
                ? Mathf.Clamp01(Vector2.Dot(puntoPlano - inicio, delta) / longitudCuadrada)
                : 0f;
            Vector2 proyeccion = inicio + delta * proporcion;
            distanciaMinima = Mathf.Min(
                distanciaMinima,
                (puntoPlano - proyeccion).sqrMagnitude);
        }

        return distanciaMinima;
    }

    // Devuelve la dirección de flujo con la que debe entrar un tramo nuevo al engancharse en el inicio o fin
    private Vector3 AplicarSnapExtremos(Vector3 pos, out Vector3 tangenteFlujo, out bool snapRealizado, out TramoVia tramoTocado, out bool enInicio)
    {
        tangenteFlujo = Vector3.forward;
        snapRealizado = false;
        tramoTocado = null;
        enInicio = true;
        const float radioSnap = 2.0f;

        foreach (var tramo in todosLosTramos)
        {
            if (tramo == null || tramo.puntosCurva == null || tramo.puntosCurva.Count < 2)
                continue;

            Vector3 inicio = tramo.puntosCurva[0];
            Vector3 fin = tramo.puntosCurva[tramo.puntosCurva.Count - 1];

            if (DistanciaHorizontal(pos, inicio) < radioSnap)
            {
                tangenteFlujo = tramo.tangenteInicio;
                snapRealizado = true;
                tramoTocado = tramo;
                enInicio = true;
                return inicio;
            }

            if (DistanciaHorizontal(pos, fin) < radioSnap)
            {
                tangenteFlujo = tramo.tangenteFin;
                snapRealizado = true;
                tramoTocado = tramo;
                enInicio = false;
                return fin;
            }
        }

        return pos;
    }

    private static float DistanciaHorizontal(Vector3 a, Vector3 b)
    {
        return Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
    }

    private Vector3 CalcularPuntoBezierCubico(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float u = 1f - t;
        float tt = t * t;
        float uu = u * u;
        float uuu = uu * u;
        float ttt = tt * t;

        return (uuu * p0) + (3f * uu * t * p1) + (3f * u * tt * p2) + (ttt * p3);
    }

    private float CalcularLongitudPuntos(List<Vector3> pts)
    {
        float total = 0f;
        for (int i = 0; i < pts.Count - 1; i++)
            total += Vector3.Distance(pts[i], pts[i + 1]);
        return total;
    }

    public void CancelarConstruccion()
    {
        construyendo = false;
        tieneTangentePrevia = false;
        tramoAnclaOrigen = null;
        longitudPreviewActual = 0f;
        tramoActualEsValido = false;
        previewLR.enabled = false;
    }

    private bool RegistrarGeometriaTramo(TramoVia tramo)
    {
        GestorRedBloques gestor = ResolverGestorRedBloques();
        if (tramo.puntosCarrilIda == null || tramo.puntosCarrilIda.Count < 2)
        {
            Debug.LogError($"El tramo {tramo.name} no tiene puntos suficientes en el carril de ida.", tramo);
            return false;
        }

        string idIda = tramo.ObtenerIdRedBloques();
        if (!gestor.BloquesPorTramo.ContainsKey(idIda))
        {
            gestor.RegistrarTramo(
                idIda,
                tramo.puntosCarrilIda,
                tramo.VelocidadMaximaMs,
                tramo.Electrificado,
                tramo.tipoVia == TipoVia.ViaSimple,
                false,
                tramo.ObtenerSentidoPreferente());
        }

        if (tramo.tipoVia == TipoVia.ViaDoble)
        {
            if (tramo.puntosCarrilVuelta == null || tramo.puntosCarrilVuelta.Count < 2)
            {
                Debug.LogError($"El tramo {tramo.name} no tiene puntos suficientes en el carril de vuelta.", tramo);
                return false;
            }

            string idVuelta = tramo.ObtenerIdRedBloques(true);
            if (!gestor.BloquesPorTramo.ContainsKey(idVuelta))
            {
                gestor.RegistrarTramo(
                    idVuelta,
                    tramo.puntosCarrilVuelta,
                    tramo.VelocidadMaximaMs,
                    tramo.Electrificado,
                    false,
                    false,
                    tramo.ObtenerSentidoPreferente(true));
            }
        }

        return true;
    }

    private bool AsegurarGeometriaRegistrada(TramoVia tramo)
    {
        GestorRedBloques gestor = ResolverGestorRedBloques();
        if (tramo.tipoVia == TipoVia.ViaDoble)
        {
            return gestor.BloquesPorTramo.ContainsKey(tramo.ObtenerIdRedBloques()) &&
                   gestor.BloquesPorTramo.ContainsKey(tramo.ObtenerIdRedBloques(true)) ||
                   RegistrarGeometriaTramo(tramo);
        }

        return gestor.BloquesPorTramo.ContainsKey(tramo.ObtenerIdRedBloques()) ||
               RegistrarGeometriaTramo(tramo);
    }

    private void ConectarExtremosRegistrados(TramoVia tramo)
    {
        if (!AsegurarGeometriaRegistrada(tramo))
            return;

        for (int i = 0; i < tramo.tramosConectadosInicio.Count; i++)
            ConectarConVecino(tramo, false, tramo.tramosConectadosInicio[i]);
        for (int i = 0; i < tramo.tramosConectadosFin.Count; i++)
            ConectarConVecino(tramo, true, tramo.tramosConectadosFin[i]);
    }

    private void ConectarConVecino(TramoVia tramo, bool extremoFinal, TramoVia vecino)
    {
        if (vecino == null || vecino == tramo ||
            !AsegurarGeometriaRegistrada(tramo) ||
            !AsegurarGeometriaRegistrada(vecino))
            return;

        Vector3 puntoConexion = ObtenerExtremoCentro(tramo, extremoFinal);
        bool extremoFinalVecino =
            Vector3.Distance(puntoConexion, ObtenerExtremoCentro(vecino, true)) <
            Vector3.Distance(puntoConexion, ObtenerExtremoCentro(vecino, false));

        GestorRedBloques gestor = ResolverGestorRedBloques();
        float distanciaMaxima = Mathf.Max(0.5f, ConfiguracionEscala.SeparacionCarriles * 0.75f);
        int carrilesTramo = tramo.tipoVia == TipoVia.ViaDoble ? 2 : 1;
        int carrilesVecino = vecino.tipoVia == TipoVia.ViaDoble ? 2 : 1;
        for (int carrilTramo = 0; carrilTramo < carrilesTramo; carrilTramo++)
        {
            string idTramo = tramo.ObtenerIdRedBloques(carrilTramo == 1);
            Vector3 extremoTramo = ObtenerExtremoCarril(tramo, carrilTramo, extremoFinal);
            for (int carrilVecino = 0; carrilVecino < carrilesVecino; carrilVecino++)
            {
                string idVecino = vecino.ObtenerIdRedBloques(carrilVecino == 1);
                Vector3 extremoVecino = ObtenerExtremoCarril(vecino, carrilVecino, extremoFinalVecino);
                if (Vector3.Distance(extremoTramo, extremoVecino) <= distanciaMaxima)
                {
                    gestor.ConectarTramos(
                        idTramo,
                        extremoFinal,
                        idVecino,
                        extremoFinalVecino);
                }
            }
        }
    }

    private GestorRedBloques ResolverGestorRedBloques()
    {
        if (gestorRedBloques != null)
            return gestorRedBloques;

        gestorRedBloques = GetComponent<GestorRedBloques>();
        if (gestorRedBloques == null)
            gestorRedBloques = FindFirstObjectByType<GestorRedBloques>();
        if (gestorRedBloques == null)
            gestorRedBloques = gameObject.AddComponent<GestorRedBloques>();

        return gestorRedBloques;
    }

    private static Vector3 ObtenerExtremoCentro(TramoVia tramo, bool extremoFinal)
    {
        return tramo.puntosCentro[extremoFinal ? tramo.puntosCentro.Count - 1 : 0];
    }

    private static Vector3 ObtenerExtremoCarril(TramoVia tramo, int indiceCarril, bool extremoFinal)
    {
        List<Vector3> puntos = indiceCarril == 1 && tramo.tipoVia == TipoVia.ViaDoble
            ? tramo.puntosCarrilVuelta
            : tramo.puntosCarrilIda;
        return puntos[extremoFinal ? puntos.Count - 1 : 0];
    }

    public string ObtenerEstadoTexto()
    {
        string tipoTxt = tipoViaSeleccionada == TipoVia.ViaDoble ? "VÍA DOBLE (Ida/Vuelta)" : "VÍA SIMPLE (1 Sentido)";
        if (!construyendo) return $"[{tipoTxt}] Clic en mapa para iniciar vía";
        if (longitudPreviewActual < 0.5f) return $"[{tipoTxt}] Extiende el tramo";
        return tramoActualEsValido ? $"[{tipoTxt}] VÍA VÁLIDA" : $"BLOQUEADO: {motivoInvalidez}";
    }
}
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Geometría y control de una línea Punto a Punto en VÍA DOBLE con un Cruce en X (crossover)
/// antes de cada estación terminal.
///
/// Todo se mide sobre el EJE central entre las dos vías con la coordenada "s"
/// (metros a lo largo del eje, desde la terminal de inicio hacia la terminal de fin).
/// Cada vía es el eje desplazado lateralmente ±semiSeparacion. Un cambio de vía en el
/// cruce es solo una transición SUAVE del desplazamiento lateral, así que el tren nunca
/// puede girar en 90°: la trayectoria siempre es continua y con la tangente continua.
/// </summary>
public class CorredorViaDoble
{
    public const float PasoMuestreo = 0.5f;            // Resolución de los trayectos del tren
    public const float PasoEje = 1.0f;                 // Resolución del eje central
    public const float ExtensionTransicionCruce = 4f;  // La curva empieza 4 m antes del prefab para entrar suave
    public const float LargoCurvaEntradaCruce = 8f;    // Largo de cada curva de enlace (radio ≈ 40 m)
    public const float MargenTope = 0.5f;              // Distancia entre la nariz y el final del andén

    // ---------- Eje central ----------
    private readonly List<Vector3> eje = new List<Vector3>();
    private readonly List<Vector3> direccionesEje = new List<Vector3>();
    private float[] sEje = new float[0];
    public float Longitud => sEje.Length > 0 ? sEje[sEje.Length - 1] : 0f;

    public float semiSeparacion = ConfiguracionEscala.SeparacionCarriles * 0.5f;
    public float carrilIda = 1f;                      // +1 / -1: lado de la vía usada hacia +s (hacia el fin)
    public float CarrilVuelta => -carrilIda;          // Vía usada hacia -s (hacia el inicio)

    // ---------- Puntos clave (en s) ----------
    public float sEstacionInicio, sEstacionFin;
    public float sCruceInicioA, sCruceInicioB;        // Zona de transición del cruce de la terminal de inicio
    public float sCruceFinA, sCruceFinB;              // Zona de transición del cruce de la terminal de fin
    public float sTopeNarizInicio, sTopeNarizFin;     // Donde se detiene la nariz del tren en cada terminal
    public readonly List<float> sParadasIntermedias = new List<float>();

    public TerminalCorredor terminalInicio;
    public TerminalCorredor terminalFin;
    public readonly List<Tren> trenes = new List<Tren>();

    // =====================================================================
    //  CONSTRUCCIÓN
    // =====================================================================

    /// <param name="rutaIda">Vía de ida, ordenada de la estación de inicio a la de fin.</param>
    /// <param name="rutaVuelta">Vía de vuelta, ordenada de la estación de fin a la de inicio.</param>
    public static bool Construir(
        List<Vector3> rutaIda,
        List<Vector3> rutaVuelta,
        Estacion estacionInicio,
        Estacion estacionFin,
        List<Estacion> paradasIntermedias,
        IEnumerable<CruceX> cruces,
        float largoConvoy,
        out CorredorViaDoble corredor,
        out string error)
    {
        corredor = null;
        error = "";

        if (rutaIda == null || rutaVuelta == null || rutaIda.Count < 2 || rutaVuelta.Count < 2)
        {
            error = "Las vías de ida y vuelta no tienen puntos suficientes.";
            return false;
        }

        List<Vector3> ida = LimpiarPuntos(rutaIda);
        List<Vector3> vuelta = LimpiarPuntos(rutaVuelta);
        vuelta.Reverse(); // Ahora ambas van de inicio a fin
        if (ida.Count < 2 || vuelta.Count < 2)
        {
            error = "Las vías de ida y vuelta no tienen puntos suficientes.";
            return false;
        }

        CorredorViaDoble c = new CorredorViaDoble();

        // 1. Eje central: punto medio entre cada punto de la ida y su punto más cercano en la vuelta
        List<Vector3> centroBruto = new List<Vector3>(ida.Count);
        float sumaLado = 0f;
        float sumaSeparacion = 0f;
        int indiceVuelta = 0;
        for (int i = 0; i < ida.Count; i++)
        {
            Vector3 cercano = PuntoMasCercanoEnVentana(vuelta, ida[i], ref indiceVuelta, i == 0);
            Vector3 centro = (ida[i] + cercano) * 0.5f;
            centroBruto.Add(centro);

            Vector3 dir = i < ida.Count - 1 ? ida[i + 1] - ida[i] : ida[i] - ida[i - 1];
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.0001f)
            {
                Vector3 derecha = Vector3.Cross(Vector3.up, dir.normalized);
                Vector3 desdeCentro = ida[i] - centro;
                desdeCentro.y = 0f;
                sumaLado += Vector3.Dot(desdeCentro, derecha);
            }
            Vector3 diferencia = ida[i] - cercano;
            diferencia.y = 0f;
            sumaSeparacion += diferencia.magnitude;
        }

        float separacionMedia = sumaSeparacion / ida.Count;
        if (separacionMedia < ConfiguracionEscala.SeparacionCarriles * 0.5f)
        {
            error = "La ida y la vuelta parecen usar la misma vía; revisa que todo el trazado sea de vía doble.";
            return false;
        }
        c.carrilIda = sumaLado >= 0f ? 1f : -1f;
        c.semiSeparacion = ConfiguracionEscala.SeparacionCarriles * 0.5f;

        // 2. Remuestrear el eje cada 1 m y extenderlo en línea recta más allá de ambas terminales
        List<Vector3> centro1m = Remuestrear(centroBruto, PasoEje);
        if (centro1m.Count < 2)
        {
            error = "El trazado entre las terminales es demasiado corto.";
            return false;
        }
        float extension = ConfiguracionEscala.LargoEstacion * 0.5f + 12f;
        Vector3 dirIni = DireccionHorizontal(centro1m[1] - centro1m[0]);
        Vector3 dirFin = DireccionHorizontal(centro1m[centro1m.Count - 1] - centro1m[centro1m.Count - 2]);
        int pasosExtension = Mathf.CeilToInt(extension / PasoEje);
        for (int k = 1; k <= pasosExtension; k++)
            centro1m.Insert(0, centro1m[0] - dirIni * PasoEje);
        for (int k = 1; k <= pasosExtension; k++)
            centro1m.Add(centro1m[centro1m.Count - 1] + dirFin * PasoEje);

        c.eje.AddRange(centro1m);
        c.CalcularDatosEje();

        // 2b. Validación: la línea no puede tener saltos ni alejarse de los rieles (evita rutas "invisibles" en línea recta)
        const float SaltoMaximo = 25f;
        const float DesvioMaximo = 8f;
        for (int i = 1; i < ida.Count; i++)
        {
            float salto = DistanciaHorizontal(ida[i - 1], ida[i]);
            if (salto > SaltoMaximo)
            {
                error = $"La vía de ida tiene un salto de {salto:0} m sin rieles cerca de {ida[i]} (punto {i} de {ida.Count}).";
                return false;
            }
        }
        for (int i = 1; i < vuelta.Count; i++)
        {
            float salto = DistanciaHorizontal(vuelta[i - 1], vuelta[i]);
            if (salto > SaltoMaximo)
            {
                error = $"La vía de vuelta tiene un salto de {salto:0} m sin rieles cerca de {vuelta[i]} (punto {i} de {vuelta.Count}).";
                return false;
            }
        }
        for (int i = 0; i < ida.Count; i += 4)
        {
            c.Proyectar(ida[i], out float desvio);
            if (desvio > DesvioMaximo)
            {
                error = $"El eje calculado se aleja {desvio:0} m de la vía de ida cerca de {ida[i]}. " +
                        "Revisa que ida y vuelta recorran los mismos tramos.";
                return false;
            }
        }

        // 3. Estaciones terminales e intermedias proyectadas sobre el eje
        c.sEstacionInicio = c.Proyectar(estacionInicio.PuntoVia, out _);
        c.sEstacionFin = c.Proyectar(estacionFin.PuntoVia, out _);
        if (c.sEstacionFin - c.sEstacionInicio < ConfiguracionEscala.LargoEstacion)
        {
            error = "Las estaciones terminales están demasiado cerca entre sí.";
            return false;
        }

        float semiLargoEstacion = ConfiguracionEscala.LargoEstacion * 0.5f;
        c.sTopeNarizInicio = c.sEstacionInicio - (semiLargoEstacion - MargenTope);
        c.sTopeNarizFin = c.sEstacionFin + (semiLargoEstacion - MargenTope);

        if (paradasIntermedias != null)
        {
            foreach (Estacion parada in paradasIntermedias)
            {
                if (parada == null) continue;
                float s = c.Proyectar(parada.PuntoVia, out float lateral);
                if (lateral < 8f && s > c.sEstacionInicio && s < c.sEstacionFin)
                    c.sParadasIntermedias.Add(s);
            }
            c.sParadasIntermedias.Sort();
        }

        // 4. Cruces en X: el más cercano a cada terminal, dentro del trazado
        bool hayCruceInicio = false, hayCruceFin = false;
        float mejorInicio = float.MaxValue, mejorFin = float.MinValue;
        if (cruces != null)
        {
            foreach (CruceX cruce in cruces)
            {
                if (cruce == null || !cruce.gameObject.activeInHierarchy || cruce.name.StartsWith("Preview_"))
                    continue;

                float sCentro = c.Proyectar(cruce.transform.position, out float lateral);
                if (lateral > ConfiguracionEscala.SeparacionCarriles ||
                    sCentro <= c.sEstacionInicio || sCentro >= c.sEstacionFin)
                    continue;

                c.ZonaDelCruce(cruce, sCentro, out float a, out float b);

                if (sCentro < mejorInicio)
                {
                    mejorInicio = sCentro;
                    c.sCruceInicioA = a;
                    c.sCruceInicioB = b;
                    hayCruceInicio = true;
                }
                if (sCentro > mejorFin)
                {
                    mejorFin = sCentro;
                    c.sCruceFinA = a;
                    c.sCruceFinB = b;
                    hayCruceFin = true;
                }
            }
        }

        if (!hayCruceInicio || !hayCruceFin || Mathf.Approximately(mejorInicio, mejorFin))
        {
            error = "Falta un Cruce en X sobre la vía doble antes de CADA estación terminal (se necesitan dos).";
            return false;
        }

        // 5. El tren completo debe caber entre el cruce y el final del andén para poder invertir la marcha
        float largoNecesario = largoConvoy + 2f;
        float espacioInicio = c.sCruceInicioA - c.sTopeNarizInicio;
        float espacioFin = c.sTopeNarizFin - c.sCruceFinB;
        if (espacioInicio < largoNecesario)
        {
            error = $"El Cruce en X de {estacionInicio.nombreEstacion} está muy cerca de la estación: el tren mide " +
                    $"{largoConvoy:0} m y solo hay {espacioInicio:0} m entre el cruce y el final del andén. " +
                    $"Aléjalo unos {largoNecesario - espacioInicio:0} m más o usa menos vagones.";
            return false;
        }
        if (espacioFin < largoNecesario)
        {
            error = $"El Cruce en X de {estacionFin.nombreEstacion} está muy cerca de la estación: el tren mide " +
                    $"{largoConvoy:0} m y solo hay {espacioFin:0} m entre el cruce y el final del andén. " +
                    $"Aléjalo unos {largoNecesario - espacioFin:0} m más o usa menos vagones.";
            return false;
        }

        // 6. Terminales. Andén 0 = el que se alcanza en recto al llegar; andén 1 = el que se alcanza cruzando.
        c.terminalInicio = new TerminalCorredor($"Terminal {estacionInicio.nombreEstacion}");
        c.terminalInicio.carrilAnden[0] = c.CarrilVuelta;
        c.terminalInicio.carrilAnden[1] = c.carrilIda;

        c.terminalFin = new TerminalCorredor($"Terminal {estacionFin.nombreEstacion}");
        c.terminalFin.carrilAnden[0] = c.carrilIda;
        c.terminalFin.carrilAnden[1] = c.CarrilVuelta;

        corredor = c;
        return true;
    }

    private void ZonaDelCruce(CruceX cruce, float sCentro, out float a, out float b)
    {
        if (cruce.TieneAnclajes)
        {
            a = float.MaxValue;
            b = float.MinValue;
            foreach (Transform anclaje in new[] { cruce.entradaCarril1, cruce.salidaCarril1, cruce.entradaCarril2, cruce.salidaCarril2 })
            {
                float s = Proyectar(anclaje.position, out _);
                a = Mathf.Min(a, s);
                b = Mathf.Max(b, s);
            }
            if (b - a < 4f)
            {
                a = sCentro - ConfiguracionEscala.LargoCruceX * 0.5f;
                b = sCentro + ConfiguracionEscala.LargoCruceX * 0.5f;
            }
        }
        else
        {
            a = sCentro - ConfiguracionEscala.LargoCruceX * 0.5f;
            b = sCentro + ConfiguracionEscala.LargoCruceX * 0.5f;
        }

        a -= ExtensionTransicionCruce;
        b += ExtensionTransicionCruce;
    }

    // =====================================================================
    //  TRAYECTOS
    // =====================================================================

    /// <summary>
    /// Genera el trayecto de un tren desde el andén de una terminal hasta el andén de la otra.
    /// Empieza en el centro de la cabina que queda en el tope de salida y termina donde
    /// debe quedar el centro de la cabina delantera en el tope de llegada.
    /// </summary>
    public void ConstruirTrayecto(
        bool haciaFin,
        int andenSalida,
        int andenLlegada,
        float largoCabina,
        List<Vector3> puntos,
        List<float> sPuntos)
    {
        puntos.Clear();
        sPuntos.Clear();

        float semiCabina = largoCabina * 0.5f;
        float s0, s1, carrilPlatInicio, carrilPrincipal, carrilPlatFin;
        if (haciaFin)
        {
            s0 = sTopeNarizInicio + semiCabina;
            s1 = sTopeNarizFin - semiCabina;
            carrilPlatInicio = terminalInicio.carrilAnden[andenSalida];
            carrilPrincipal = carrilIda;
            carrilPlatFin = terminalFin.carrilAnden[andenLlegada];
        }
        else
        {
            s0 = sTopeNarizFin - semiCabina;
            s1 = sTopeNarizInicio + semiCabina;
            carrilPlatFin = terminalFin.carrilAnden[andenSalida];
            carrilPrincipal = CarrilVuelta;
            carrilPlatInicio = terminalInicio.carrilAnden[andenLlegada];
        }

        int pasos = Mathf.Max(2, Mathf.CeilToInt(Mathf.Abs(s1 - s0) / PasoMuestreo));
        for (int i = 0; i <= pasos; i++)
        {
            float s = Mathf.Lerp(s0, s1, i / (float)pasos);
            float factor = FactorCarril(s, carrilPlatInicio, carrilPrincipal, carrilPlatFin);
            puntos.Add(PuntoEnCarril(s, factor));
            sPuntos.Add(s);
        }
    }

    /// <summary>Vía completa sin cambios de vía, para dibujar la línea en el mapa.</summary>
    public List<Vector3> ConstruirCarrilVisual(bool ida)
    {
        List<Vector3> puntos = new List<Vector3>();
        float carril = ida ? carrilIda : CarrilVuelta;
        float s0 = ida ? sTopeNarizInicio : sTopeNarizFin;
        float s1 = ida ? sTopeNarizFin : sTopeNarizInicio;
        int pasos = Mathf.Max(2, Mathf.CeilToInt(Mathf.Abs(s1 - s0) / 2f));
        for (int i = 0; i <= pasos; i++)
            puntos.Add(PuntoEnCarril(Mathf.Lerp(s0, s1, i / (float)pasos), carril));
        return puntos;
    }

    /// <summary>Desplazamiento lateral (−1..+1) a lo largo del eje, con curvas de enlace suaves en los cruces.</summary>
    private float FactorCarril(float s, float carrilPlatInicio, float carrilPrincipal, float carrilPlatFin)
    {
        if (s < sCruceFinA)
        {
            float u = PerfilCambioVia(s - sCruceInicioA, sCruceInicioB - sCruceInicioA);
            return Mathf.Lerp(carrilPlatInicio, carrilPrincipal, u);
        }
        float v = PerfilCambioVia(s - sCruceFinA, sCruceFinB - sCruceFinA);
        return Mathf.Lerp(carrilPrincipal, carrilPlatFin, v);
    }

    /// <summary>
    /// Perfil de cambio de vía (0 → 1): curva de enlace, tramo diagonal recto (igual que los rieles
    /// del prefab en X) y contracurva. La pendiente es continua, por eso el tren gira de forma gradual.
    /// </summary>
    private static float PerfilCambioVia(float x, float largo)
    {
        if (x <= 0f) return 0f;
        if (x >= largo) return 1f;

        float e = Mathf.Min(LargoCurvaEntradaCruce, largo * 0.4f);
        float m = 1f / (largo - e);
        if (x < e)
            return m * x * x / (2f * e);
        if (x <= largo - e)
            return m * e * 0.5f + m * (x - e);
        float y = largo - x;
        return 1f - m * y * y / (2f * e);
    }

    // =====================================================================
    //  GEOMETRÍA DEL EJE
    // =====================================================================

    private void CalcularDatosEje()
    {
        sEje = new float[eje.Count];
        for (int i = 1; i < eje.Count; i++)
            sEje[i] = sEje[i - 1] + DistanciaHorizontal(eje[i - 1], eje[i]);

        direccionesEje.Clear();
        for (int i = 0; i < eje.Count; i++)
        {
            Vector3 anterior = eje[Mathf.Max(0, i - 1)];
            Vector3 siguiente = eje[Mathf.Min(eje.Count - 1, i + 1)];
            direccionesEje.Add(DireccionHorizontal(siguiente - anterior));
        }
    }

    public Vector3 PuntoEnCarril(float s, float factorLateral)
    {
        Vector3 centro = PuntoEje(s, out Vector3 direccion);
        Vector3 derecha = Vector3.Cross(Vector3.up, direccion);
        Vector3 punto = centro + derecha * (factorLateral * semiSeparacion);
        return punto;
    }

    private Vector3 PuntoEje(float s, out Vector3 direccion)
    {
        int n = eje.Count;
        if (s <= 0f)
        {
            direccion = direccionesEje[0];
            return eje[0] + direccion * s;
        }
        if (s >= sEje[n - 1])
        {
            direccion = direccionesEje[n - 1];
            return eje[n - 1] + direccion * (s - sEje[n - 1]);
        }

        int i = BuscarSegmento(sEje, s);
        float largo = sEje[i + 1] - sEje[i];
        float t = largo > 0.0001f ? (s - sEje[i]) / largo : 0f;
        direccion = DireccionHorizontal(Vector3.Lerp(direccionesEje[i], direccionesEje[i + 1], t));
        return Vector3.Lerp(eje[i], eje[i + 1], t);
    }

    /// <summary>Devuelve la coordenada s del punto del eje más cercano a "posicion".</summary>
    public float Proyectar(Vector3 posicion, out float distanciaLateral)
    {
        float mejorS = 0f;
        float mejorDist = float.MaxValue;
        Vector2 p = new Vector2(posicion.x, posicion.z);

        for (int i = 0; i < eje.Count - 1; i++)
        {
            Vector2 a = new Vector2(eje[i].x, eje[i].z);
            Vector2 b = new Vector2(eje[i + 1].x, eje[i + 1].z);
            Vector2 ab = b - a;
            float largo2 = ab.sqrMagnitude;
            float t = largo2 > 0.000001f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / largo2) : 0f;
            float d = (a + ab * t - p).sqrMagnitude;
            if (d < mejorDist)
            {
                mejorDist = d;
                mejorS = Mathf.Lerp(sEje[i], sEje[i + 1], t);
            }
        }

        distanciaLateral = Mathf.Sqrt(mejorDist);
        return mejorS;
    }

    // =====================================================================
    //  UTILIDADES
    // =====================================================================

    public bool HayAndenLibre(out TerminalCorredor terminal, out int anden)
    {
        anden = terminalInicio.AndenLibre();
        terminal = terminalInicio;
        if (anden >= 0) return true;

        anden = terminalFin.AndenLibre();
        terminal = terminalFin;
        return anden >= 0;
    }

    public static int BuscarSegmento(float[] acumuladas, float valor)
    {
        int bajo = 0;
        int alto = acumuladas.Length - 2;
        while (bajo < alto)
        {
            int medio = (bajo + alto + 1) / 2;
            if (acumuladas[medio] <= valor) bajo = medio;
            else alto = medio - 1;
        }
        return Mathf.Clamp(bajo, 0, Mathf.Max(0, acumuladas.Length - 2));
    }

    private static Vector3 PuntoMasCercanoEnVentana(List<Vector3> polilinea, Vector3 p, ref int indice, bool busquedaCompleta)
    {
        int desde = busquedaCompleta ? 0 : Mathf.Max(0, indice - 10);
        int hasta = busquedaCompleta ? polilinea.Count - 2 : Mathf.Min(polilinea.Count - 2, indice + 80);
        Vector3 mejor = polilinea[Mathf.Clamp(indice, 0, polilinea.Count - 1)];
        float mejorDist = float.MaxValue;

        for (int i = desde; i <= hasta; i++)
        {
            Vector3 a = polilinea[i];
            Vector3 ab = polilinea[i + 1] - a;
            ab.y = 0f;
            Vector3 ap = p - a;
            ap.y = 0f;
            float largo2 = ab.sqrMagnitude;
            float t = largo2 > 0.000001f ? Mathf.Clamp01(Vector3.Dot(ap, ab) / largo2) : 0f;
            Vector3 candidato = Vector3.Lerp(polilinea[i], polilinea[i + 1], t);
            float d = DistanciaHorizontal(candidato, p);
            if (d < mejorDist)
            {
                mejorDist = d;
                mejor = candidato;
                indice = i;
            }
        }
        return mejor;
    }

    private static List<Vector3> LimpiarPuntos(List<Vector3> origen)
    {
        List<Vector3> resultado = new List<Vector3>(origen.Count);
        foreach (Vector3 p in origen)
        {
            if (resultado.Count == 0 || DistanciaHorizontal(resultado[resultado.Count - 1], p) > 0.05f)
                resultado.Add(p);
        }
        return resultado;
    }

    private static List<Vector3> Remuestrear(List<Vector3> puntos, float paso)
    {
        List<Vector3> resultado = new List<Vector3>();
        if (puntos.Count < 2) return resultado;

        float[] acumuladas = new float[puntos.Count];
        for (int i = 1; i < puntos.Count; i++)
            acumuladas[i] = acumuladas[i - 1] + DistanciaHorizontal(puntos[i - 1], puntos[i]);

        float largo = acumuladas[acumuladas.Length - 1];
        int cantidad = Mathf.Max(2, Mathf.CeilToInt(largo / paso) + 1);
        for (int k = 0; k < cantidad; k++)
        {
            float objetivo = largo * k / (cantidad - 1f);
            int i = BuscarSegmento(acumuladas, objetivo);
            float tramo = acumuladas[i + 1] - acumuladas[i];
            float t = tramo > 0.0001f ? (objetivo - acumuladas[i]) / tramo : 0f;
            resultado.Add(Vector3.Lerp(puntos[i], puntos[i + 1], t));
        }
        return resultado;
    }

    private static Vector3 DireccionHorizontal(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 0.000001f ? v.normalized : Vector3.forward;
    }

    private static float DistanciaHorizontal(Vector3 a, Vector3 b)
    {
        float dx = b.x - a.x;
        float dz = b.z - a.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }
}

/// <summary>
/// Estado de una estación terminal con dos andenes y un Cruce en X.
/// Solo un tren a la vez puede usar la zona del cruce (entrando o saliendo).
/// </summary>
public class TerminalCorredor
{
    public readonly string nombre;
    public readonly float[] carrilAnden = new float[2];  // [0] = andén recto desde la llegada, [1] = andén cruzando
    public readonly Tren[] andenes = new Tren[2];
    private readonly float[] tiempoLlegada = new float[2];
    public Tren reservaCruce;
    public float intervaloMinimoSalida = 20f;
    private float tiempoUltimaSalida = -999f;

    public TerminalCorredor(string nombreTerminal)
    {
        nombre = nombreTerminal;
    }

    public int AndenLibre()
    {
        if (andenes[0] == null) return 0;
        if (andenes[1] == null) return 1;
        return -1;
    }

    public int AndenDe(Tren tren)
    {
        if (tren == null) return -1;
        if (andenes[0] == tren) return 0;
        if (andenes[1] == tren) return 1;
        return -1;
    }

    /// <summary>Asigna un andén y reserva el cruce al mismo tiempo. Devuelve −1 si debe esperar.</summary>
    public int SolicitarEntrada(Tren tren)
    {
        int yaAsignado = AndenDe(tren);
        if (yaAsignado >= 0) return yaAsignado;
        if (reservaCruce != null && reservaCruce != tren) return -1;

        int libre = AndenLibre();
        if (libre < 0) return -1;

        andenes[libre] = tren;
        reservaCruce = tren;
        return libre;
    }

    /// <summary>Ocupa un andén directamente (al despachar un tren nuevo).</summary>
    public void OcuparAnden(Tren tren, int anden)
    {
        andenes[anden] = tren;
        tiempoLlegada[anden] = Time.time;
    }

    public void RegistrarLlegada(Tren tren)
    {
        int anden = AndenDe(tren);
        if (anden >= 0) tiempoLlegada[anden] = Time.time;
    }

    public bool IntentarSalir(Tren tren, float tiempoEsperado, float tiempoMinimo)
    {
        int anden = AndenDe(tren);
        if (anden < 0) return true; // No debería ocurrir: deja salir para no bloquear la línea
        if (tiempoEsperado < tiempoMinimo) return false;
        if (reservaCruce != null && reservaCruce != tren) return false;
        if (Time.time - tiempoUltimaSalida < intervaloMinimoSalida) return false;

        // Sale primero el que llegó antes
        int otro = 1 - anden;
        if (andenes[otro] != null && andenes[otro].EsperandoEnAnden && tiempoLlegada[otro] < tiempoLlegada[anden])
            return false;

        reservaCruce = tren;
        tiempoUltimaSalida = Time.time;
        return true;
    }

    public void LiberarCruce(Tren tren)
    {
        if (reservaCruce == tren) reservaCruce = null;
    }

    public void LiberarAnden(Tren tren)
    {
        if (andenes[0] == tren) andenes[0] = null;
        if (andenes[1] == tren) andenes[1] = null;
    }

    public void LiberarTodo(Tren tren)
    {
        LiberarCruce(tren);
        LiberarAnden(tren);
    }
}

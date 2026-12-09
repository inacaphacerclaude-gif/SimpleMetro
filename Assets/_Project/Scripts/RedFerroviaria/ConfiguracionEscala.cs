public static class ConfiguracionEscala
{
    // Vías y Cruce en X (1 unidad Unity = 1 metro; riel a 0.12 m del suelo)
    public const float AlturaRielSobreSuelo = 0.12f;
    public const float SeparacionCarriles = 4.0f;          // Vías paralelas a ±2.0 m del eje
    public const float AnchoRiel = 0.34f;                  // Solo respaldo LineRenderer
    public const float LargoCruceX = 20.0f;

    // Catenaria y Postes

    // Convoy Push-Pull (Punta 22m + Vagones 20m + Punta 22m)
    public const float LargoModuloTren = 20.0f;
    public const float AnchoModuloTren = 2.8f;
    public const float AltoModuloTren = 3.55f;
    public const float SeparacionAcopleModulos = 1.2f;     // Espacio libre entre coches donde va el conector/fuelle
    public const float SeparacionEntreUnidades = 0.8f;     // Espacio entre dos unidades acopladas (cabina con cabina)
    public const float LargoCabinaUnidad = 21.9f;          // 2 × 21.9 + 1.2 = 45 m por unidad simple
    // Estaciones y Distancias de Seguridad (andenes para unidades dobles)
    public const float LargoEstacion = 110.0f;
    public const float DistanciaMinimaEstacionCruce = 65.0f;
    public const float AnchoPlataforma = 1.6f;
    public const float AltoPlataforma = 0.70f;
    public const float DesplazamientoLateralPlataforma = 4.25f;         // ±2.0m vía + 1.4m tren + 0.85m mitad andén
    public const float DesplazamientoLateralPlataformaViaSimple = 2.25f;
    public const float RadioMinimoCurvaVia = 300.0f;
    public const float RadioMinimoCurvaEstacion = 300.0f;
    public const float DistanciaBordeAgujas = 16.0f;       // Justo fuera de los 14 m de semilargo de estación
    public const float DistanciaInicioAgujas = 36.0f;      // 16 m + 20 m del CruceX

    // Velocidad y Frenado
    public const float VelocidadMaximaEstandar = 33.3f;
    public const float AceleracionEstandar = 8.0f;
    public const float MargenFrenado = 10.0f;
    public const float MargenSeguridadTrenes = 25.0f;
    public const float DistanciaPrudenteBase = 95.0f;
    public const float LongitudCantonMetros = 250.0f;
    public const float LongitudSubcantonMetros = 100.0f;
    public const float DistanciaMinimaTrenesMetros = 1000.0f;
    public const float MasaLocomotoraEstandarKg = 80000.0f;
    public const float MasaVagonEstandarKg = 45000.0f;
    public const float FuerzaFrenadoLocomotoraEstandarN = 80000.0f;
    public const float FuerzaFrenadoVagonEstandarN = 45000.0f;

    // HUD / Velocímetro
    public const float VelocimetroKmhPorUnidad = 3.6f;  // m/s → km/h
    public const float VelocimetroSuavizado = 6f;       // segundos de respuesta al cambiar valor
}
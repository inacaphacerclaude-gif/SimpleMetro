using System;
using UnityEngine;

public enum VelocidadSimulacion
{
    Pausa = 0,
    Normal = 1,
    Rapida = 2,
    Acelerada = 4
}

public class RelojSimulacion : MonoBehaviour
{
    public const float PasoFijoSegundos = 0.05f;

    public static RelojSimulacion Instancia { get; private set; }

    [SerializeField, Min(1)] private int diaActual = 1;
    [SerializeField, Range(0, 23)] private int horaDelDia;
    [SerializeField, Range(0, 59)] private int minutoDeHora;
    [SerializeField, Min(0f)] private float minutosJuegoPorSegundoReal = 1f;
    [SerializeField] private VelocidadSimulacion velocidadActual = VelocidadSimulacion.Normal;

    private float acumulador;
    private double minutosAcumulados;

    public int DiaActual => diaActual;
    public int HoraDelDia => horaDelDia;
    public int MinutoDeHora => minutoDeHora;
    public VelocidadSimulacion VelocidadActual => velocidadActual;
    public float AlphaInterpolacion =>
        velocidadActual == VelocidadSimulacion.Pausa
            ? 1f
            : Mathf.Clamp01(acumulador / PasoFijoSegundos);

    public event Action<float> OnTickSimulacion;
    public event Action<VelocidadSimulacion> OnVelocidadCambiada;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ReiniciarInstancia()
    {
        Instancia = null;
    }

    private void Awake()
    {
        if (Instancia != null && Instancia != this)
        {
            Destroy(this);
            return;
        }

        Instancia = this;
    }

    private void OnDestroy()
    {
        if (Instancia == this)
            Instancia = null;
    }

    private void Update()
    {
        acumulador += Mathf.Min(Time.unscaledDeltaTime, 0.1f) * (int)velocidadActual;

        while (acumulador >= PasoFijoSegundos)
        {
            acumulador -= PasoFijoSegundos;
            AvanzarCalendario();
            OnTickSimulacion?.Invoke(PasoFijoSegundos);
        }
    }

    public void EstablecerVelocidad(VelocidadSimulacion nuevaVelocidad)
    {
        if (!Enum.IsDefined(typeof(VelocidadSimulacion), nuevaVelocidad))
            throw new ArgumentOutOfRangeException(nameof(nuevaVelocidad), nuevaVelocidad, "Velocidad de simulacion no valida.");

        if (velocidadActual == nuevaVelocidad)
            return;

        velocidadActual = nuevaVelocidad;
        OnVelocidadCambiada?.Invoke(velocidadActual);
    }

    private void AvanzarCalendario()
    {
        minutosAcumulados += PasoFijoSegundos * (double)minutosJuegoPorSegundoReal;
        int minutosTranscurridos = (int)minutosAcumulados;
        if (minutosTranscurridos == 0)
            return;

        minutosAcumulados -= minutosTranscurridos;
        int minutosDelDia = horaDelDia * 60 + minutoDeHora + minutosTranscurridos;
        diaActual += minutosDelDia / (24 * 60);
        minutosDelDia %= 24 * 60;
        horaDelDia = minutosDelDia / 60;
        minutoDeHora = minutosDelDia % 60;
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(ControladorTren))]
public class VistaConvoy : MonoBehaviour
{
    [Serializable]
    public sealed class ModuloVisual
    {
        public Transform modulo;
        [Min(0f)] public float desplazamientoCentroMetros;
        [Min(0.01f)] public float longitudMetros = 20f;
        [Range(0.01f, 0.49f)] public float fraccionBogie = 0.35f;
        public float centroLocalZ;
    }

    [SerializeField] private List<ModuloVisual> modulos = new List<ModuloVisual>();
    [SerializeField] private Camera camaraTechoDelantera;
    [SerializeField] private Camera camaraTechoTrasera;
    [SerializeField] private float alturaConectorMetros = 1.9f;
    [SerializeField] private Vector3 escalaFallbackConector = new Vector3(1.7f, 2.15f, 1.3f);

    private readonly List<bool> modulosInvertidos = new List<bool>();
    private readonly List<Transform> conectores = new List<Transform>();
    private ControladorTren controlador;
    private Camera camaraPrincipal;
    private bool camaraPrincipalEstabaHabilitada;
    private AudioListener audioListenerPrincipal;
    private bool audioListenerPrincipalEstabaHabilitado;
    private CamaraCenital camaraCenital;
    private bool camaraCenitalEstabaHabilitada;
    private CamaraTren camaraTren;
    private bool vistaCabinaActiva;

    public List<ModuloVisual> Modulos => modulos;
    public List<bool> ModulosInvertidos => modulosInvertidos;
    public List<Transform> Conectores => conectores;
    public Vector3 EscalaFallbackConector => escalaFallbackConector;
    public bool VistaCabinaActiva => vistaCabinaActiva;

    public void ConfigurarCamaras(Camera delantera, Camera trasera)
    {
        camaraTechoDelantera = delantera;
        camaraTechoTrasera = trasera;
        HabilitarCamara(camaraTechoDelantera, false);
        HabilitarCamara(camaraTechoTrasera, false);
    }

    private void Awake()
    {
        controlador = GetComponent<ControladorTren>();
        camaraTren = GetComponentInChildren<CamaraTren>(true);
        HabilitarCamara(camaraTechoDelantera, false);
        HabilitarCamara(camaraTechoTrasera, false);
    }

    private void LateUpdate()
    {
        if (controlador == null || !controlador.Inicializado)
            return;

        ActualizarTransformRaiz();
        float centroInterpolado = controlador.PosicionCentroInterpoladaMetros;
        ActualizarModulos(centroInterpolado);
        ActualizarConectores(centroInterpolado);
        if (vistaCabinaActiva && camaraTren == null)
            ActualizarCamaraSegunSentido();
    }

    private void OnDisable()
    {
        CerrarVistaCabina();
    }

    public void AlternarVistaCabina(Camera camaraPrincipal)
    {
        if (vistaCabinaActiva)
        {
            CerrarVistaCabina();
            return;
        }

        if (camaraPrincipal == null)
        {
            Debug.LogError("AlternarVistaCabina necesita la camara principal.", this);
            return;
        }
        if (camaraTren == null &&
            (camaraTechoDelantera == null || camaraTechoTrasera == null))
        {
            Debug.LogError("VistaConvoy necesita ambas camaras de techo asignadas.", this);
            return;
        }
        if (camaraPrincipal == camaraTechoDelantera || camaraPrincipal == camaraTechoTrasera)
        {
            Debug.LogError("La camara principal no puede ser una de las camaras de techo.", this);
            return;
        }

        this.camaraPrincipal = camaraPrincipal;
        camaraPrincipalEstabaHabilitada = camaraPrincipal.enabled;
        audioListenerPrincipal = camaraPrincipal.GetComponent<AudioListener>();
        audioListenerPrincipalEstabaHabilitado =
            audioListenerPrincipal != null && audioListenerPrincipal.enabled;
        camaraCenital = camaraPrincipal.GetComponentInParent<CamaraCenital>();
        camaraCenitalEstabaHabilitada = camaraCenital != null && camaraCenital.enabled;
        vistaCabinaActiva = true;
        HabilitarCamara(camaraTechoDelantera, false);
        HabilitarCamara(camaraTechoTrasera, false);
        if (camaraTren != null)
            camaraTren.ActivarVistaCabina(true);
        else
        {
            Debug.LogWarning(
                "No se encontró CamaraTren en el convoy; se usarán las cámaras de techo configuradas.",
                this);
            ActualizarCamaraSegunSentido();
        }
        camaraPrincipal.enabled = false;
        if (audioListenerPrincipal != null)
            audioListenerPrincipal.enabled = false;
        if (camaraCenital != null)
            camaraCenital.enabled = false;
    }

    private void CerrarVistaCabina()
    {
        HabilitarCamara(camaraTechoDelantera, false);
        HabilitarCamara(camaraTechoTrasera, false);
        if (camaraTren != null)
            camaraTren.ActivarVistaCabina(false);

        if (camaraPrincipal != null)
            camaraPrincipal.enabled = camaraPrincipalEstabaHabilitada;
        if (audioListenerPrincipal != null)
            audioListenerPrincipal.enabled = audioListenerPrincipalEstabaHabilitado;
        if (camaraCenital != null)
            camaraCenital.enabled = camaraCenitalEstabaHabilitada;

        camaraPrincipal = null;
        audioListenerPrincipal = null;
        camaraCenital = null;
        vistaCabinaActiva = false;
    }

    private void ActualizarModulos(float centroInterpolado)
    {
        int sentido = controlador.SentidoMarcha;
        for (int i = 0; i < modulos.Count; i++)
        {
            ModuloVisual modulo = modulos[i];
            if (modulo == null || modulo.modulo == null ||
                !EsFinito(modulo.longitudMetros) || modulo.longitudMetros <= 0f)
                continue;

            float distanciaCentro = centroInterpolado +
                sentido * modulo.desplazamientoCentroMetros;
            float distanciaBogie = modulo.longitudMetros *
                Mathf.Clamp(modulo.fraccionBogie, 0.01f, 0.49f);
            Vector3 bogieA = controlador.EvaluarPuntoEnRuta(
                distanciaCentro - sentido * distanciaBogie);
            Vector3 bogieB = controlador.EvaluarPuntoEnRuta(
                distanciaCentro + sentido * distanciaBogie);
            Vector3 direccion = bogieB - bogieA;
            Quaternion rotacion = direccion.sqrMagnitude > 0.0001f
                ? Quaternion.LookRotation(direccion.normalized, Vector3.up)
                : modulo.modulo.rotation;
            if (i < modulosInvertidos.Count && modulosInvertidos[i])
                rotacion *= Quaternion.Euler(0f, 180f, 0f);
            Vector3 centro = (bogieA + bogieB) * 0.5f;
            Vector3 correccionPivote = rotacion * new Vector3(0f, 0f, modulo.centroLocalZ);
            modulo.modulo.SetPositionAndRotation(centro - correccionPivote, rotacion);
        }
    }

    private void ActualizarConectores(float centroInterpolado)
    {
        int cantidad = Mathf.Min(conectores.Count, Mathf.Max(0, modulos.Count - 1));
        int sentido = controlador.SentidoMarcha;
        for (int i = 0; i < cantidad; i++)
        {
            Transform conector = conectores[i];
            ModuloVisual moduloA = modulos[i];
            ModuloVisual moduloB = modulos[i + 1];
            if (conector == null || moduloA == null || moduloB == null)
                continue;

            float centroA = centroInterpolado +
                sentido * moduloA.desplazamientoCentroMetros;
            float centroB = centroInterpolado +
                sentido * moduloB.desplazamientoCentroMetros;
            Vector3 extremoTrasero = controlador.EvaluarPuntoEnRuta(
                centroA - sentido * moduloA.longitudMetros * 0.5f) +
                Vector3.up * alturaConectorMetros;
            Vector3 extremoDelantero = controlador.EvaluarPuntoEnRuta(
                centroB + sentido * moduloB.longitudMetros * 0.5f) +
                Vector3.up * alturaConectorMetros;
            Vector3 direccion = extremoDelantero - extremoTrasero;
            Quaternion rotacion = direccion.sqrMagnitude > 0.0001f
                ? Quaternion.LookRotation(direccion.normalized, Vector3.up)
                : conector.rotation;
            conector.SetPositionAndRotation(
                (extremoTrasero + extremoDelantero) * 0.5f,
                rotacion);
            conector.gameObject.SetActive(true);
        }
    }

    private void ActualizarTransformRaiz()
    {
        float centroRuta = controlador.PosicionCentroInterpoladaMetros;
        Vector3 posicion = controlador.EvaluarPuntoEnRuta(centroRuta);
        float desplazamiento = controlador.SentidoMarcha * 0.5f;
        Vector3 puntoA = controlador.EvaluarPuntoEnRuta(centroRuta - desplazamiento);
        Vector3 puntoB = controlador.EvaluarPuntoEnRuta(centroRuta + desplazamiento);
        Vector3 direccion = puntoB - puntoA;
        Quaternion rotacion = direccion.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(direccion.normalized, Vector3.up)
            : transform.rotation;
        transform.SetPositionAndRotation(posicion, rotacion);
    }

    private void ActualizarCamaraSegunSentido()
    {
        bool marchaHaciaAdelante = controlador == null || controlador.SentidoMarcha >= 0;
        Camera camaraActiva = marchaHaciaAdelante ? camaraTechoDelantera : camaraTechoTrasera;
        Camera camaraInactiva = marchaHaciaAdelante ? camaraTechoTrasera : camaraTechoDelantera;
        HabilitarCamara(camaraActiva, true);
        HabilitarCamara(camaraInactiva, false);
    }

    private static void HabilitarCamara(Camera camara, bool habilitada)
    {
        if (camara != null)
            camara.enabled = habilitada;
    }

    private static bool EsFinito(float valor)
    {
        return !float.IsNaN(valor) && !float.IsInfinity(valor);
    }
}

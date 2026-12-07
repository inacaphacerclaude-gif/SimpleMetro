using UnityEngine;
using UnityEngine.InputSystem;

public class CamaraCenital : MonoBehaviour
{
    [Header("Movimiento")]
    public float velocidadTeclado = 25f;
    public float velocidadArrastre = 0.05f;
    public Vector2 limitesMapa = new Vector2(90f, 90f);

    [Header("Rotación")]
    public float velocidadRotacion = 180f;

    [Header("Zoom Ortográfico")]
    public float zoomMinimo = 5f;
    public float zoomMaximo = 40f;
    public float velocidadZoom = 2f;

    private Camera cam;
    private Transform rigTransform;
    private Transform objetivoSeguimiento;
    private bool siguiendo;
    private Vector3 posTarget;
    private float zoomTarget;
    private Quaternion rotacionTarget;

    public bool Siguiendo => siguiendo && objetivoSeguimiento != null;
    public Transform ObjetivoSeguimiento => objetivoSeguimiento;
    public Tren TrenSeguido =>
        Siguiendo && objetivoSeguimiento != null ? objetivoSeguimiento.GetComponentInParent<Tren>() : null;
    public event System.Action<Tren> OnTrenSeguidoCambiado;

    void Start()
    {
        cam = GetComponent<Camera>();
        if (cam == null)
            cam = GetComponentInChildren<Camera>();

        if (cam == null)
        {
            Debug.LogError("CamaraCenital necesita una Camera en este objeto o en uno de sus hijos.", this);
            enabled = false;
            return;
        }

        // La cámara está lejos del suelo (p. ej. 1000 m). Con el Far por defecto (1000) lo que está al ras
        // del suelo se corta y solo se ven los objetos altos (postes, cables). Se fuerza un Far suficiente.
        cam.nearClipPlane = Mathf.Max(cam.nearClipPlane, 0.3f);
        cam.farClipPlane = Mathf.Max(cam.farClipPlane, 5000f);

        rigTransform = cam.transform == transform && transform.parent != null
            ? transform.parent
            : transform;
        posTarget = rigTransform.position;
        zoomTarget = cam.orthographicSize;
        rotacionTarget = rigTransform.rotation;
    }

    void Update()
    {
        var keyboard = Keyboard.current;
        var mouse = Mouse.current;
        if (siguiendo && objetivoSeguimiento == null)
            DejarDeSeguir();

        if (keyboard != null)
        {
            if (keyboard.qKey.wasPressedThisFrame)
                rotacionTarget = Quaternion.AngleAxis(-90f, Vector3.up) * rotacionTarget;
            if (keyboard.eKey.wasPressedThisFrame)
                rotacionTarget = Quaternion.AngleAxis(90f, Vector3.up) * rotacionTarget;
        }

        bool moverTeclado = keyboard != null &&
            (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed ||
             keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed ||
             keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed ||
             keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed);
        bool arrastrar = mouse != null && (mouse.rightButton.isPressed || mouse.middleButton.isPressed);

        // 1. Movimiento con teclado (WASD / Flechas)
        Vector2 inputDir = Vector2.zero;
        if (keyboard != null)
        {
            if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) inputDir.y += 1;
            if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed) inputDir.y -= 1;
            if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) inputDir.x += 1;
            if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) inputDir.x -= 1;
        }

        Vector3 derecha = Vector3.ProjectOnPlane(rigTransform.right, Vector3.up).normalized;
        Vector3 adelante = Vector3.ProjectOnPlane(rigTransform.forward, Vector3.up).normalized;
        Vector3 movimiento = (derecha * inputDir.x + adelante * inputDir.y).normalized *
                             (velocidadTeclado * Time.deltaTime);
        if (Siguiendo && ((keyboard != null && keyboard.escapeKey.wasPressedThisFrame) || moverTeclado || arrastrar))
            DejarDeSeguir();

        if (Siguiendo)
        {
            posTarget = new Vector3(objetivoSeguimiento.position.x, rigTransform.position.y, objetivoSeguimiento.position.z);
        }
        else
        {
            posTarget += movimiento;

            // 2. Arrastre con clic derecho o rueda presionada
            if (arrastrar)
            {
                Vector2 delta = mouse.delta.ReadValue();
                float factorZoom = cam.orthographicSize / 15f;
                posTarget -= (derecha * delta.x + adelante * delta.y) * (velocidadArrastre * factorZoom);
            }

            // Limitar dentro del mapa solo al mover libremente
            posTarget.x = Mathf.Clamp(posTarget.x, -limitesMapa.x, limitesMapa.x);
            posTarget.z = Mathf.Clamp(posTarget.z, -limitesMapa.y, limitesMapa.y);
        }

        // 3. Zoom con la rueda del ratón
        if (mouse != null)
        {
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f)
            {
                zoomTarget -= Mathf.Sign(scroll) * velocidadZoom;
                zoomTarget = Mathf.Clamp(zoomTarget, zoomMinimo, zoomMaximo);
            }
        }

        // Aplicar suavizado
        rigTransform.position = Vector3.Lerp(rigTransform.position, posTarget, Time.deltaTime * 12f);
        rigTransform.rotation = Quaternion.RotateTowards(
            rigTransform.rotation, rotacionTarget, velocidadRotacion * Time.deltaTime);
        cam.orthographicSize = Mathf.Lerp(cam.orthographicSize, zoomTarget, Time.deltaTime * 12f);
    }

    public void Seguir(Transform objetivo)
    {
        if (objetivo == null)
        {
            DejarDeSeguir();
            return;
        }

        objetivoSeguimiento = objetivo;
        siguiendo = true;
        posTarget = new Vector3(objetivo.position.x, rigTransform.position.y, objetivo.position.z);
        OnTrenSeguidoCambiado?.Invoke(objetivo.GetComponentInParent<Tren>());
    }

    public void DejarDeSeguir()
    {
        objetivoSeguimiento = null;
        siguiendo = false;
        if (rigTransform != null)
            posTarget = rigTransform.position;
        OnTrenSeguidoCambiado?.Invoke(null);
    }
}

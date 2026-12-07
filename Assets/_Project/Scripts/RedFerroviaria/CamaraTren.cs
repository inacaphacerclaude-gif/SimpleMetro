using UnityEngine;

public class CamaraTren : MonoBehaviour
{
    public Camera camaraCabina;
    public Vector3 offsetCabina = new Vector3(0f, 4.2f, 1.5f); // Altura del techo y un poco adelante
    public float suavizado = 5f;

    void Start()
    {
        if (camaraCabina == null)
        {
            // Creamos una cámara automáticamente si no la asignas
            GameObject go = new GameObject("Cam_Cabina");
            go.transform.SetParent(transform);
            camaraCabina = go.AddComponent<Camera>();
            camaraCabina.fieldOfView = 70f; // Un poco más abierto para ver el paisaje
            camaraCabina.nearClipPlane = 0.1f;
        }
        camaraCabina.transform.localPosition = offsetCabina;
        camaraCabina.transform.localRotation = Quaternion.Euler(5f, 0f, 0f); // Ligeramente hacia abajo
        camaraCabina.gameObject.SetActive(false); // Empieza apagada
    }

    public void ActivarVistaCabina(bool activa)
    {
        if (camaraCabina != null) camaraCabina.gameObject.SetActive(activa);
    }
}
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// Añádelo al objeto GestorRed, dale Play y mira la Consola.
/// Muestra qué falta para que funcionen la construcción y el HUD. Bórralo cuando todo funcione.
/// </summary>
public class DiagnosticoRed : MonoBehaviour
{
    void Start()
    {
        Revisar("GestorLineas", GetComponent<GestorLineas>() != null,
            "Falta el componente GestorLineas en este objeto. Añádelo (Add Component > Gestor Lineas).");
        Revisar("ConstructorVias", GetComponent<ConstructorVias>() != null, "Falta ConstructorVias.");
        Revisar("ConstructorEstaciones", GetComponent<ConstructorEstaciones>() != null, "Falta ConstructorEstaciones.");
        Revisar("ConstructorCruces", GetComponent<ConstructorCruces>() != null, "Falta ConstructorCruces.");

        Camera cam = Camera.main;
        Revisar("Camera.main", cam != null,
            "Ninguna cámara tiene la etiqueta MainCamera. Selecciona la cámara > Tag > MainCamera.");
        if (cam != null)
        {
            Revisar("Cámara ortográfica", cam.orthographic, "La cámara no es Orthographic.");
            Revisar("CamaraCenital", cam.GetComponentInParent<CamaraCenital>() != null,
                "No hay CamaraCenital en la cámara ni en su rig.");
        }

        Revisar("Mouse.current", Mouse.current != null,
            "No hay ratón del Input System. Project Settings > Player > Active Input Handling debe ser " +
            "'Input System Package (New)' o 'Both', y hay que reiniciar Unity.");
        Revisar("Keyboard.current", Keyboard.current != null, "No hay teclado del Input System (mismo ajuste).");

        EventSystem[] sistemas = FindObjectsByType<EventSystem>(FindObjectsSortMode.None);
        Debug.Log($"[Diagnóstico] EventSystems en escena: {sistemas.Length}");
        foreach (EventSystem es in sistemas)
        {
            bool viejo = es.GetComponent<StandaloneInputModule>() != null;
            if (viejo)
                Debug.LogError("[Diagnóstico] El EventSystem usa StandaloneInputModule (input viejo). " +
                    "En su Inspector pulsa 'Replace with InputSystemUIInputModule' o bórralo para que el HUD cree el suyo.", es);
        }

        Revisar("HudBasico", FindFirstObjectByType<HudBasico>() != null,
            "No existe HudBasico en la escena. Añádelo a este objeto (Add Component > Hud Basico).");
        Revisar("Canvas del HUD", FindFirstObjectByType<Canvas>() != null,
            "No hay ningún Canvas: el HUD no llegó a construirse. Mira si hay errores rojos arriba.");

        Debug.Log("[Diagnóstico] Terminado. Los mensajes [FALTA] son lo que hay que arreglar.");
    }

    void Update()
    {
        // Prueba directa del clic: cada vez que pulsas el botón izquierdo, dice dónde cae en el suelo (y = 0).
        if (Mouse.current == null || Camera.main == null) return;
        if (!Mouse.current.leftButton.wasPressedThisFrame) return;

        Ray rayo = Camera.main.ScreenPointToRay(Mouse.current.position.ReadValue());
        Plane suelo = new Plane(Vector3.up, Vector3.zero);
        if (suelo.Raycast(rayo, out float d))
            Debug.Log($"[Diagnóstico] Clic en el suelo: {rayo.GetPoint(d)}");
        else
            Debug.LogWarning("[Diagnóstico] El rayo de la cámara no toca el plano y = 0 (revisa la rotación del CameraRig).");
    }

    private static void Revisar(string nombre, bool ok, string mensajeSiFalla)
    {
        if (ok) Debug.Log($"[Diagnóstico] OK  {nombre}");
        else Debug.LogError($"[Diagnóstico] [FALTA] {nombre}: {mensajeSiFalla}");
    }
}

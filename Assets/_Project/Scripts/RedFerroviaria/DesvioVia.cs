using UnityEngine;
using System.Collections.Generic;

public class DesvioVia : TramoVia
{
    [Header("Anclajes del Desvío")]
    public Transform anclajeEntrada;
    public Transform anclajeRecto;
    public Transform anclajeDesvio;

    [Header("Estado de la Aguja")]
    public bool estaDesviado = false;

    [Header("Visuales")]
    [SerializeField] private Transform agujaMovil;
    [SerializeField] private float anguloDesviado = 5f;

    private Quaternion rotacionAgujaOriginal;

    public void ConfigurarDesvio()
    {
        if (agujaMovil != null)
            rotacionAgujaOriginal = agujaMovil.localRotation;

        List<Vector3> puntos = new List<Vector3>
        {
            anclajeEntrada.position,
            anclajeRecto.position
        };

        Vector3 tangente = (anclajeRecto.position - anclajeEntrada.position).normalized;
        base.Inicializar(puntos, tangente, tangente, Color.white, TipoVia.ViaSimple);

        foreach (Transform hijo in transform)
        {
            if (hijo.name.Contains("Riel") || hijo.name.Contains("Via") ||
                hijo.name.Contains("Cable") || hijo.name.Contains("Poste"))
                hijo.gameObject.SetActive(false);
        }
    }

    public void CambiarAguja(bool desviar)
    {
        estaDesviado = desviar;
        if (agujaMovil != null)
        {
            agujaMovil.localRotation = estaDesviado
                ? rotacionAgujaOriginal * Quaternion.Euler(0, anguloDesviado, 0)
                : rotacionAgujaOriginal;
        }
    }

    public bool TieneAnclajes => anclajeEntrada != null && anclajeRecto != null && anclajeDesvio != null;
}

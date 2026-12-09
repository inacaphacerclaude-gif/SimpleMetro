using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(GestorLineas))]
public sealed class DiagnosticoCTCInspector : Editor
{
    private bool mostrarBloques = true;
    private bool mostrarTrenes = true;
    private CentroControlTrafico centroControlTrafico;
    private GestorRedBloques gestorRedBloques;

    private void OnEnable()
    {
        ResolverReferencias();
        EditorApplication.update += RefrescarInspectorEnPlayMode;
    }

    private void OnDisable()
    {
        EditorApplication.update -= RefrescarInspectorEnPlayMode;
    }

    public override void OnInspectorGUI()
    {
        ResolverReferencias();
        DrawDefaultInspector();
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Diagnóstico CTC", EditorStyles.boldLabel);

        if (!Application.isPlaying)
        {
            EditorGUILayout.HelpBox(
                "Inicia Play Mode para consultar los bloques y las autorizaciones activas.",
                MessageType.Info);
            return;
        }

        CentroControlTrafico ctc = CentroControlTrafico.Instancia ?? centroControlTrafico;
        if (ctc == null)
        {
            EditorGUILayout.HelpBox(
                "No hay una instancia activa de CentroControlTrafico.",
                MessageType.Error);
            return;
        }

        GestorRedBloques gestor = gestorRedBloques;
        EditorGUI.BeginDisabledGroup(true);
        EditorGUILayout.ObjectField("Centro de control", ctc, typeof(CentroControlTrafico), true);
        EditorGUILayout.ObjectField("Red de bloques", gestor, typeof(GestorRedBloques), true);
        EditorGUI.EndDisabledGroup();

        if (gestor == null)
        {
            EditorGUILayout.HelpBox(
                "No hay una instancia activa de GestorRedBloques.",
                MessageType.Warning);
        }
        else
        {
            DibujarBloques(gestor);
        }

        DibujarAutorizaciones(ctc, gestor);
    }

    private void DibujarBloques(GestorRedBloques gestor)
    {
        EditorGUILayout.LabelField("Bloques registrados", gestor.BloquesPorId.Count.ToString());
        mostrarBloques = EditorGUILayout.Foldout(
            mostrarBloques,
            "Estado de los bloques",
            true);
        if (!mostrarBloques)
            return;

        List<string> ids = new List<string>(gestor.BloquesPorId.Keys);
        ids.Sort(StringComparer.Ordinal);
        for (int i = 0; i < ids.Count; i++)
        {
            BloqueVia bloque = gestor.ObtenerBloque(ids[i]);
            if (bloque == null)
                continue;

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(bloque.Id, bloque.Estado.ToString());
            EditorGUILayout.LabelField(
                "Sentido / propietario",
                $"{bloque.SentidoActivo} / {bloque.TrenPropietarioId ?? "—"}");
            EditorGUILayout.LabelField(
                "Ocupación",
                $"{bloque.TrenesEnBloque.Count} tren(es) | Límite: {bloque.VelocidadLimiteMs:F1} m/s");
            EditorGUILayout.EndVertical();
        }
    }

    private void DibujarAutorizaciones(
        CentroControlTrafico ctc,
        GestorRedBloques gestor)
    {
        ControladorTren[] controladores =
            FindObjectsByType<ControladorTren>(FindObjectsSortMode.None);
        int trenesInicializados = 0;
        for (int i = 0; i < controladores.Length; i++)
        {
            if (controladores[i] != null && controladores[i].Inicializado)
                trenesInicializados++;
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Controladores inicializados", trenesInicializados.ToString());
        mostrarTrenes = EditorGUILayout.Foldout(
            mostrarTrenes,
            "Autorizaciones de movimiento",
            true);
        if (!mostrarTrenes)
            return;

        if (trenesInicializados == 0)
        {
            EditorGUILayout.HelpBox(
                "No hay ControladorTren inicializados en la escena.",
                MessageType.Info);
            return;
        }

        for (int i = 0; i < controladores.Length; i++)
        {
            ControladorTren tren = controladores[i];
            if (tren == null || !tren.Inicializado)
                continue;

            AutorizacionMovimiento autorizacion = ctc.ObtenerAutorizacion(tren.Id);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(tren.name, EditorStyles.boldLabel);
            EditorGUILayout.LabelField("ID", tren.Id);
            EditorGUILayout.LabelField(
                "Autorización",
                autorizacion.Valida ? "Válida" : "Denegada / pendiente");
            EditorGUILayout.LabelField(
                "Velocidad autorizada",
                $"{autorizacion.VelocidadMaximaMs:F2} m/s ({autorizacion.VelocidadMaximaMs * 3.6f:F1} km/h)");
            EditorGUILayout.LabelField("Distancia libre", $"{autorizacion.DistanciaLibreMetros:F1} m");
            EditorGUILayout.LabelField(
                "Bloque limitante",
                autorizacion.BloqueLimitanteId ?? "—");
            EditorGUILayout.LabelField("Motivo", autorizacion.MotivoLimite ?? "—");

            if (gestor != null)
                DibujarEstadoRuta(tren, gestor);

            EditorGUILayout.EndVertical();
        }
    }

    private static void DibujarEstadoRuta(ControladorTren tren, GestorRedBloques gestor)
    {
        List<string> ruta = tren.RutaBloquesIds;
        if (ruta == null || ruta.Count == 0)
            return;

        EditorGUILayout.LabelField("Bloques de ruta", ruta.Count.ToString());
        for (int i = 0; i < ruta.Count; i++)
        {
            BloqueVia bloque = gestor.ObtenerBloque(ruta[i]);
            EditorGUILayout.LabelField(
                "  " + ruta[i],
                bloque != null ? bloque.Estado.ToString() : "No registrado");
        }
    }

    private void RefrescarInspectorEnPlayMode()
    {
        if (Application.isPlaying)
        {
            ResolverReferencias();
            Repaint();
        }
    }

    private void ResolverReferencias()
    {
        if (centroControlTrafico == null)
            centroControlTrafico = CentroControlTrafico.Instancia;
        if (centroControlTrafico == null)
            centroControlTrafico = FindFirstObjectByType<CentroControlTrafico>();
        if (gestorRedBloques == null)
            gestorRedBloques = FindFirstObjectByType<GestorRedBloques>();
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;

public enum EstadoBloque
{
    Libre,
    Reservado,
    Ocupado,
    Averiado
}

public class BloqueVia
{
    private EstadoBloque estadoAntesDeAveria;
    private readonly HashSet<BloqueVia> bloquesExcluyentes = new HashSet<BloqueVia>();

    public string Id { get; }
    public string TramoOrigenId { get; }
    public float LongitudMetros { get; }
    public float VelocidadLimiteMs { get; }
    public bool Electrificado { get; }
    public int SentidoPreferente { get; }
    public bool EsAnden { get; private set; }
    public bool EsPuntoCruce { get; private set; }
    public bool EsCruceX { get; private set; }
    public EstadoBloque Estado { get; private set; }
    public int SentidoActivo { get; private set; }
    public string TrenPropietarioId { get; private set; }
    public HashSet<string> TrenesEnBloque { get; } = new HashSet<string>(StringComparer.Ordinal);
    public List<Vector3> PuntosCentro { get; } = new List<Vector3>();
    public List<BloqueVia> BloquesSiguientes { get; } = new List<BloqueVia>();
    public List<BloqueVia> BloquesAnteriores { get; } = new List<BloqueVia>();
    public IReadOnlyCollection<BloqueVia> BloquesExcluyentes => bloquesExcluyentes;

    public BloqueVia(
        string id,
        string tramoOrigenId,
        List<Vector3> puntosCentro,
        float velocidadLimiteMs,
        bool electrificado,
        int sentidoPreferente,
        bool esAnden,
        bool esPuntoCruce = false,
        bool esCruceX = false)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("El ID del bloque no puede estar vacio.", nameof(id));
        if (string.IsNullOrWhiteSpace(tramoOrigenId))
            throw new ArgumentException("El ID del tramo no puede estar vacio.", nameof(tramoOrigenId));
        if (puntosCentro == null)
            throw new ArgumentNullException(nameof(puntosCentro));
        if (puntosCentro.Count < 2)
            throw new ArgumentException("Un bloque necesita al menos dos puntos centrales.", nameof(puntosCentro));
        if (float.IsNaN(velocidadLimiteMs) || float.IsInfinity(velocidadLimiteMs) || velocidadLimiteMs < 0f)
            throw new ArgumentOutOfRangeException(nameof(velocidadLimiteMs));
        if (sentidoPreferente < -1 || sentidoPreferente > 1)
            throw new ArgumentOutOfRangeException(nameof(sentidoPreferente));

        Id = id;
        TramoOrigenId = tramoOrigenId;
        VelocidadLimiteMs = velocidadLimiteMs;
        Electrificado = electrificado;
        SentidoPreferente = sentidoPreferente;
        EsAnden = esAnden;
        EsPuntoCruce = esPuntoCruce;
        EsCruceX = esCruceX;

        float longitud = 0f;
        for (int i = 0; i < puntosCentro.Count; i++)
        {
            PuntosCentro.Add(puntosCentro[i]);
            if (i > 0)
                longitud += Vector3.Distance(puntosCentro[i - 1], puntosCentro[i]);
        }

        if (longitud <= 0f)
            throw new ArgumentException("La longitud del bloque debe ser mayor que cero.", nameof(puntosCentro));

        LongitudMetros = longitud;
        Estado = EstadoBloque.Libre;
    }

    public bool PuedeReservar(string trenId, int sentido)
    {
        if (!PuedeCircular(trenId, sentido) || Estado == EstadoBloque.Averiado)
            return false;
        if (TieneBloqueExcluyenteOcupado(trenId))
            return false;

        if (Estado == EstadoBloque.Libre)
            return TrenesEnBloque.Count == 0 ||
                   (TrenesEnBloque.Count == 1 && TrenesEnBloque.Contains(trenId));

        return (Estado == EstadoBloque.Reservado || Estado == EstadoBloque.Ocupado) &&
               string.Equals(TrenPropietarioId, trenId, StringComparison.Ordinal);
    }

    public void AgregarBloqueExcluyente(BloqueVia bloque)
    {
        if (bloque != null && bloque != this)
            bloquesExcluyentes.Add(bloque);
    }

    public void QuitarBloqueExcluyente(BloqueVia bloque)
    {
        if (bloque != null)
            bloquesExcluyentes.Remove(bloque);
    }

    public void MarcarComoPuntoCruce()
    {
        EsPuntoCruce = true;
    }

    public void EstablecerEsAnden(bool valor)
    {
        EsAnden = valor;
    }

    public void MarcarComoCruceX()
    {
        EsPuntoCruce = true;
        EsCruceX = true;
    }

    public bool Reservar(string trenId, int sentido)
    {
        if (!PuedeReservar(trenId, sentido))
            return false;

        if (Estado == EstadoBloque.Libre)
        {
            Estado = EstadoBloque.Reservado;
            SentidoActivo = sentido;
            TrenPropietarioId = trenId;
        }
        else
        {
            SentidoActivo = sentido;
        }

        return true;
    }

    public bool MarcarOcupacionFisica(string trenId, int sentido)
    {
        if (string.IsNullOrWhiteSpace(trenId) || (sentido != 1 && sentido != -1))
            return false;

        bool habiaOcupantes = TrenesEnBloque.Count > 0;
        bool reservadoPorOtroTren = Estado == EstadoBloque.Reservado &&
            !string.Equals(TrenPropietarioId, trenId, StringComparison.Ordinal);
        bool ocupadoPorOtroTren = Estado == EstadoBloque.Ocupado &&
            !string.Equals(TrenPropietarioId, trenId, StringComparison.Ordinal);
        bool averiado = Estado == EstadoBloque.Averiado;
        foreach (string trenOcupante in TrenesEnBloque)
        {
            if (!string.Equals(trenOcupante, trenId, StringComparison.Ordinal))
                return false;
        }
        if (reservadoPorOtroTren || ocupadoPorOtroTren)
            return false;

        if (!habiaOcupantes)
        {
            SentidoActivo = sentido;
            TrenPropietarioId = trenId;
        }
        else
        {
            SentidoActivo = sentido;
        }

        TrenesEnBloque.Add(trenId);
        if (!averiado)
            Estado = EstadoBloque.Ocupado;

        return true;
    }

    public bool LiberarOcupacionFisica(string trenId)
    {
        if (string.IsNullOrWhiteSpace(trenId) || !TrenesEnBloque.Remove(trenId))
            return false;

        if (string.Equals(TrenPropietarioId, trenId, StringComparison.Ordinal))
        {
            TrenPropietarioId = null;
            foreach (string trenRestante in TrenesEnBloque)
            {
                TrenPropietarioId = trenRestante;
                break;
            }
        }

        if (TrenesEnBloque.Count == 0)
        {
            if (Estado == EstadoBloque.Averiado)
            {
                if (estadoAntesDeAveria == EstadoBloque.Ocupado)
                    SentidoActivo = 0;
            }
            else if (Estado == EstadoBloque.Ocupado)
            {
                Estado = EstadoBloque.Libre;
                SentidoActivo = 0;
                TrenPropietarioId = null;
            }
        }

        return true;
    }

    public bool LiberarReserva(string trenId)
    {
        if (string.IsNullOrWhiteSpace(trenId) ||
            !string.Equals(TrenPropietarioId, trenId, StringComparison.Ordinal))
            return false;

        if (Estado == EstadoBloque.Averiado)
        {
            if (estadoAntesDeAveria != EstadoBloque.Reservado)
                return false;

            estadoAntesDeAveria = EstadoBloque.Libre;
        }
        else if (Estado != EstadoBloque.Reservado)
        {
            return false;
        }
        else
        {
            Estado = EstadoBloque.Libre;
        }

        SentidoActivo = 0;
        TrenPropietarioId = null;
        return true;
    }

    public void EstablecerAveria(bool averiado)
    {
        if (averiado)
        {
            if (Estado == EstadoBloque.Averiado)
                return;

            estadoAntesDeAveria = Estado;
            Estado = EstadoBloque.Averiado;
            return;
        }

        if (Estado != EstadoBloque.Averiado)
            return;

        if (TrenesEnBloque.Count > 0)
        {
            Estado = EstadoBloque.Ocupado;
            if (TrenPropietarioId == null || !TrenesEnBloque.Contains(TrenPropietarioId))
            {
                foreach (string tren in TrenesEnBloque)
                {
                    TrenPropietarioId = tren;
                    break;
                }
            }
        }
        else if (estadoAntesDeAveria == EstadoBloque.Reservado && TrenPropietarioId != null)
        {
            Estado = EstadoBloque.Reservado;
        }
        else
        {
            Estado = EstadoBloque.Libre;
            SentidoActivo = 0;
            TrenPropietarioId = null;
        }
    }

    private bool PuedeCircular(string trenId, int sentido)
    {
        return !string.IsNullOrWhiteSpace(trenId) &&
               (sentido == 1 || sentido == -1);
    }

    private bool TieneBloqueExcluyenteOcupado(string trenId)
    {
        foreach (BloqueVia bloque in bloquesExcluyentes)
        {
            if (bloque.Estado == EstadoBloque.Averiado)
                return true;

            if ((bloque.Estado == EstadoBloque.Reservado ||
                 bloque.Estado == EstadoBloque.Ocupado) &&
                !string.IsNullOrEmpty(bloque.TrenPropietarioId) &&
                !string.Equals(bloque.TrenPropietarioId, trenId, StringComparison.Ordinal))
                return true;

            foreach (string trenOcupante in bloque.TrenesEnBloque)
            {
                if (!string.Equals(trenOcupante, trenId, StringComparison.Ordinal))
                    return true;
            }
        }

        return false;
    }
}

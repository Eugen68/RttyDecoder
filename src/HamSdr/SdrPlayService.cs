// HamSdr - IQ de la receptoare SDR pentru skimmere.
// Copyright (c) 2026 Eugen Trifu, YO9VA - licenta MIT.
// Preluat din CWKey-YO9VA (partea SDRplay scrisa de YO9VA), relicentiat MIT de autor.

using System.Diagnostics;

namespace HamSdr;

/// <summary>
/// Serviciul Windows "SDRplay API Service" (fara el niciun program nu vede RSP-ul): se verifica si se porneste cu
/// "sc.exe". Serviciul cade uneori (eroare interna a API-ului), iar Windows il lasa oprit dupa cateva incercari.
/// </summary>
public static class SdrPlayService
{
    public const string Name = "SDRplayAPIService";

    /// <summary>Adevarat daca serviciul exista si e oprit; fals daca merge, lipseste sau nu se stie.</summary>
    public static bool IsStopped() => Query() is string s && s.Contains("STOPPED", StringComparison.Ordinal);

    /// <summary>Adevarat daca serviciul merge.</summary>
    public static bool IsRunning() => Query() is string s && s.Contains("RUNNING", StringComparison.Ordinal);

    /// <summary>Porneste serviciul si asteapta cel mult <paramref name="waitMs"/> sa mearga. Adevarat daca merge.</summary>
    public static bool TryStart(int waitMs = 6000)
    {
        if (!OperatingSystem.IsWindows()) return false;
        Run("start " + Name);
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < waitMs)
        {
            if (IsRunning()) { Thread.Sleep(1000); return true; }   // o secunda ca sa gaseasca receptoarele
            Thread.Sleep(300);
        }
        return IsRunning();
    }

    private static string? Query() => OperatingSystem.IsWindows() ? Run("query " + Name) : null;

    private static string? Run(string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("sc.exe", args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            });
            if (p == null) return null;
            string o = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            return o;
        }
        catch { return null; }
    }
}

using System.Collections.Immutable;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HamContest;

namespace RttyDecoder.Wpf.Contest;

/// <summary>Un concurs din lista: inclus in program (Path null) sau definit de utilizator (fisier JSON).</summary>
public sealed record ContestChoice(ContestDefinition Definition, string? Path = null)
{
    public bool IsCustom => Path != null;
    public override string ToString() => IsCustom ? Definition.Name + " · al meu" : Definition.Name;
}
public sealed record PendingContestContact(string Callsign, string Report, string FixedExchange, DateTimeOffset Time);
/// <summary>Sesiunea salvata: definitia concursului (JSON) merge cu ea, ca sa se redeschida si dupa schimbari in program.</summary>
public sealed record ContestDocument(int Version, string DefinitionJson, string SessionJson, string SentReport, string FixedExchange,
    PendingContestContact? PendingContact, ContestDraft? Draft = null, string CabrilloHeaders = "");

/// <summary>All mutable contest data lives in the user's profile, never beside the executable.</summary>
public sealed class ContestFiles
{
    public const int DocumentVersion = 2;
    public string Root { get; }
    public string MyContestsFolder => System.IO.Path.Combine(Root, "Contests", "MyContests");
    public string MacrosFolder => System.IO.Path.Combine(Root, "Contests", "Macros");
    public string SessionsFolder => System.IO.Path.Combine(Root, "Contests", "Sessions");
    public string LastSessionFile => System.IO.Path.Combine(Root, "Contests", "last-session.txt");
    public static string DefaultRoot => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "YO9VA", "RttyDecoder");
    public static string DefaultExportFolder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "RttyDecoder", "Logs");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private readonly Action<string, string> _write;

    public ContestFiles(string? root = null, Action<string, string>? write = null)
    {
        Root = System.IO.Path.GetFullPath(root ?? DefaultRoot);
        _write = write ?? AtomicWrite;
        Directory.CreateDirectory(MyContestsFolder); Directory.CreateDirectory(MacrosFolder); Directory.CreateDirectory(SessionsFolder);
    }

    /// <summary>Concursurile incluse, apoi cele proprii. Un fisier propriu stricat apare in <paramref name="errors"/>.</summary>
    public ImmutableArray<ContestChoice> ListContests(ICollection<string>? errors = null)
    {
        var list = ImmutableArray.CreateBuilder<ContestChoice>();
        list.AddRange(ContestCatalog.All.Select(c => new ContestChoice(c)));
        foreach (string path in Directory.EnumerateFiles(MyContestsFolder, "*.json").Order(StringComparer.OrdinalIgnoreCase))
        {
            try { list.Add(new(ContestDefinition.FromJson(ReadText(path)), path)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException)
            { errors?.Add(System.IO.Path.GetFileName(path) + ": " + error.Message); }
        }
        return list.ToImmutable();
    }

    /// <summary>Salveaza un concurs propriu (MyContests\&lt;Id&gt;.json); un Id al unui concurs inclus nu se poate folosi.</summary>
    public string SaveCustom(ContestDefinition definition)
    {
        definition.Checked();
        if (ContestCatalog.Find(definition.Id) != null) throw new ArgumentException("Numele este al unui concurs inclus in program. Alegeti alt nume.");
        string path = System.IO.Path.Combine(MyContestsFolder, definition.Id + ".json");
        _write(path, definition.ToJson());
        return path;
    }

    public string NewSessionPath(string name) => System.IO.Path.Combine(SessionsFolder, SafeName(name) + "-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8] + ".contest.json");
    public void Save(string path, ContestDocument document) => _write(path, JsonSerializer.Serialize(document, Json));
    public ContestDocument Load(string path)
    {
        var document = JsonSerializer.Deserialize<ContestDocument>(ReadText(path), Json) ?? throw new InvalidDataException("Sesiune goala.");
        if (document.Version == 1)
            throw new InvalidDataException("Sesiunea a fost facuta cu o definitie UDC (versiunea veche a programului) si nu se mai poate deschide. Jurnalul ei ramane in fisier.");
        if (document.Version != DocumentVersion || string.IsNullOrEmpty(document.DefinitionJson) || string.IsNullOrEmpty(document.SessionJson))
            throw new InvalidDataException("Format de sesiune necunoscut sau incomplet.");
        return document;
    }
    public void Remember(string path) { try { _write(LastSessionFile, System.IO.Path.GetFullPath(path)); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    public string? LastSession() { try { return File.Exists(LastSessionFile) ? ReadText(LastSessionFile).Trim() : null; } catch (IOException) { return null; } }
    public static string ReadText(string path)
    {
        using var file = File.OpenRead(path);
        using var reader = new StreamReader(file, new UTF8Encoding(false, true), true);
        return reader.ReadToEnd();
    }

    /// <summary>Macro-urile F1-F7, cate un fisier pe concurs (Macros\&lt;Id&gt;.macros.json).</summary>
    public string MacroPath(string contestId)
    {
        // Restored sessions can come from another machine; only accept a plain identifier.
        if (contestId.Length == 0 || !contestId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new InvalidDataException("Identificatorul concursului nu este valid.");
        return System.IO.Path.Combine(MacrosFolder, contestId + ".macros.json");
    }

    private static string SafeName(string name)
    {
        var text = new string(name.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray()).Trim('-');
        return text.Length == 0 ? "contest" : text;
    }

    public static void AtomicWrite(string path, string text) => AtomicWrite(path, text, overwrite: true);

    internal static void AtomicWrite(string path, string text, bool overwrite)
    {
        path = System.IO.Path.GetFullPath(path); string directory = System.IO.Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory); string temporary = System.IO.Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            { using var writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen: true); writer.Write(text); writer.Flush(); stream.Flush(true); }
            File.Move(temporary, path, overwrite);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

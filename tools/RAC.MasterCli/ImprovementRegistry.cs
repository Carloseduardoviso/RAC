using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RAC.MasterCli;

public static class ImprovementRegistry
{
    public static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    static readonly HashSet<string> Types = new(StringComparer.Ordinal) {
        "IDEIA", "SOLICITACAO", "INCIDENTE", "FEEDBACK", "OPORTUNIDADE" };

    public static Improvement[] Read(string path)
    {
        if (!File.Exists(path)) return [];
        var json = File.ReadAllText(path, Encoding.UTF8);
        if (string.IsNullOrWhiteSpace(json)) return [];
        return JsonSerializer.Deserialize<Improvement[]>(json, JsonOptions)
            ?? throw new InvalidDataException("Registro nao contem lista valida.");
    }

    public static Improvement Register(string path, string type, string title, string description,
        string origin, string requirement = "", string owner = "", bool dryRun = false)
    {
        if (!Types.Contains(type) || !Between(title,8,160) || !Between(description,15,1200)
            || !Between(origin,3,240) || owner.Length > 100
            || (requirement.Length > 0 && !Regex.IsMatch(requirement, @"^\d{2}(\.\d{2})+$"))
            || new[]{title, description, origin, requirement, owner}.Any(s => s.Any(char.IsControl)))
            throw new ArgumentException("Campos da melhoria invalidos.");
        string directory = Path.GetDirectoryName(Path.GetFullPath(path))
            ?? throw new ArgumentException("Caminho invalido.");
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException(directory);
        using var held = Acquire(path + ".lock");
        var entries = Read(path).ToList();
        var ids = entries.Select(e=>e.Id).ToArray();
        if (ids.Any(id=>!Regex.IsMatch(id, @"^MEL-\d{6}$"))
            || ids.Distinct(StringComparer.Ordinal).Count()!=ids.Length)
            throw new InvalidDataException("IDs existentes invalidos ou repetidos.");
        int next=1;
        while(ids.Contains($"MEL-{next:D6}",StringComparer.Ordinal)) next++;
        if(next>999999) throw new InvalidOperationException("Limite de IDs atingido.");
        var item = new Improvement {
            Id=$"MEL-{next:D6}", Type=type, Title=title.Trim(),
            Description=description.Trim(), Origin=origin.Trim(),
            Requirement=requirement, Owner=owner.Trim(), Status="PROPOSTA",
            CreatedUtc=DateTimeOffset.UtcNow.ToString("O")
        };
        if(!dryRun) {
            entries.Add(item);
            WriteAtomically(path, JsonSerializer.Serialize(entries, JsonOptions) + Environment.NewLine);
        }
        return item;
    }

    public static void WriteAtomically(string path, string content)
    {
        string tmp=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!,
            ".RAC-MELHORIAS-"+Guid.NewGuid().ToString("N")+".tmp");
        try {
            File.WriteAllText(tmp,content,new UTF8Encoding(false));
            File.Move(tmp,path,overwrite:true);
        } finally {if(File.Exists(tmp)) File.Delete(tmp);}
    }

    private static FileStream Acquire(string path)
    {
        for(int attempt=0;attempt<60;attempt++) {
            try {return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
            catch(IOException) when(attempt<59) {Thread.Sleep(100);}
        }
        throw new IOException("Registro ocupado.");
    }
    private static bool Between(string s,int low,int high) => !string.IsNullOrWhiteSpace(s)
        && s.Length>=low && s.Length<=high;
}

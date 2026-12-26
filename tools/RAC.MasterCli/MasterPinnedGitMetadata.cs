using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace RAC.MasterCli;

// Read only pinned object metadata, no checkout, hooks, imports, external
// diff/textconv, network protocols or inherited credential environment.
internal sealed class MasterPinnedGitMetadata
{
    private const int MaximumTreeBytes=2*1024*1024;
    private const int MaximumEntries=4096;
    private const int MaximumHeaderBytes=4096;
    private const int MaximumErrorBytes=16384;
    private static readonly UTF8Encoding StrictUtf8=new(false,true);
    private static readonly string[] ExtensionNames=["Directory.Build.props","Directory.Build.targets","Directory.Packages.props"];
    private readonly string root,git;
    private readonly CancellationToken ct;
    private long remainingOutputBytes=32L*1024*1024;
    internal sealed record Projection(Dictionary<string,byte[]> Blobs,string[] Extensions);

    internal MasterPinnedGitMetadata(string root,CancellationToken ct)
    {this.root=root;this.ct=ct;git=FindGit(root);}

    internal static bool IsObjectId(string? value)=>value is {Length:40}&&value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');

    internal static bool Within(string parent,string target)
    {
        var relative=Path.GetRelativePath(parent,target);
        return !Path.IsPathRooted(relative)&&relative!=".."&&!relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal)&&
            !relative.StartsWith(".."+Path.AltDirectorySeparatorChar,StringComparison.Ordinal);
    }

    internal void VerifyCommit(string commit)
    {
        try
        {
            var top=Path.GetFullPath(Text(Run(["rev-parse","--show-toplevel"],MaximumHeaderBytes)).TrimEnd('\r','\n'));
            if(!string.Equals(Path.TrimEndingDirectorySeparator(top),Path.TrimEndingDirectorySeparator(root),
                OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal)||
                Text(Run(["cat-file","-t",commit],64)).TrimEnd('\r','\n')!="commit"||
                Text(Run(["rev-parse","--verify",commit+"^{commit}"],128)).TrimEnd('\r','\n')!=commit)
                throw Unavailable();
        }
        catch(Exception error) when(error is IOException or ArgumentException or DecoderFallbackException or OperationCanceledException)
        {throw Unavailable();}
    }

    internal sealed record ScopeTreeEntry(string Mode,string ObjectId);
    internal sealed record ScopeTreeSnapshot(IReadOnlyDictionary<string,ScopeTreeEntry> Files,
        IReadOnlyDictionary<string,string> Directories);

    // Read the actual commit header rather than a symbolic ref, history walk
    // or replace/graft-dependent parent projection. Commit content is not
    // returned; only the exact single direct parent can satisfy the receipt.
    internal bool IsSingleDirectParent(string candidate,string baseline)
    {
        var raw=Run(["cat-file","commit",candidate],64*1024);
        var end=raw.AsSpan().IndexOf("\n\n"u8);
        if(end<=0)throw Unavailable();
        var lines=Text(raw.AsSpan(0,end)).Split('\n');
        if(lines.Length==0||!lines[0].StartsWith("tree ",StringComparison.Ordinal)||
            !IsObjectId(lines[0][5..]))throw Unavailable();
        var parents=new List<string>();int i=1;
        for(;i<lines.Length&&lines[i].StartsWith("parent ",StringComparison.Ordinal);i++)
        {
            var id=lines[i][7..];
            if(!IsObjectId(id))throw Unavailable();
            parents.Add(id);
        }
        if(lines.Skip(i).Any(x=>x=="parent"||x.StartsWith("parent ",StringComparison.Ordinal)))
            throw Unavailable();
        return parents.Count==1&&parents[0]==baseline;
    }

    // Bounded full recursive tree metadata only. Do not filter by declared
    // paths: a deletion, mode change or unannounced addition must be visible.
    // No blob is read; names/aliases outside scope are never emitted.
    internal ScopeTreeSnapshot ReadScopeTree(string commit)
    {
        // -t is mandatory: raw Git plumbing can add empty subtrees that
        // recursive file-only output omits, even though the tree changed.
        var raw=Text(Run(["ls-tree","--full-tree","-r","-t","-z",commit],MaximumTreeBytes));
        if(raw.Length==0)return new(new Dictionary<string,ScopeTreeEntry>(StringComparer.Ordinal),
            new Dictionary<string,string>(StringComparer.Ordinal));
        if(raw[^1]!='\0')throw Unavailable();
        var entries=raw.Split('\0');
        if(entries.Length-1>MaximumEntries)throw Unavailable();
        var files=new Dictionary<string,ScopeTreeEntry>(StringComparer.Ordinal);
        var directories=new HashSet<string>(StringComparer.Ordinal);
        var explicitDirectories=new Dictionary<string,string>(StringComparer.Ordinal);
        var aliases=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in entries.SkipLast(1))
        {
            ct.ThrowIfCancellationRequested();
            var separator=entry.IndexOf('\t');
            if(separator<=0)throw Unavailable();
            var header=entry[..separator].Split(' ');
            var path=entry[(separator+1)..];
            var tree=header.Length==3&&header[0]=="040000"&&header[1]=="tree";
            if(header.Length!=3||!IsObjectId(header[2])||header[2].All(c=>c=='0')||
                !((header[0] is "100644" or "100755" or "120000")&&header[1]=="blob"||
                    header[0]=="160000"&&header[1]=="commit"||tree)||
                path.Length is <1 or >512||path.Contains('\\')||path.Contains(':')||path.Any(char.IsControl))
                throw Unavailable();
            var segments=path.Split('/');
            var prefix="";
            for(int i=0;i<segments.Length;i++)
            {
                var segment=segments[i];
                if(segment.Length==0||segment is "." or ".."||segment.EndsWith('.')||segment.EndsWith(' '))
                    throw Unavailable();
                prefix=prefix.Length==0?segment:prefix+"/"+segment;
                if(aliases.TryGetValue(prefix,out var canonical)&&canonical!=prefix)throw Unavailable();
                aliases.TryAdd(prefix,prefix);
                if(i<segments.Length-1)
                {
                    if(files.ContainsKey(prefix))throw Unavailable();
                    directories.Add(prefix);
                }
                else if(tree)
                {
                    if(files.ContainsKey(prefix)||!explicitDirectories.TryAdd(path,header[2]))throw Unavailable();
                }
                else if(directories.Contains(prefix)||explicitDirectories.ContainsKey(prefix)||
                    !files.TryAdd(path,new(header[0],header[2])))throw Unavailable();
            }
        }
        // Reject explicit empty trees (or inconsistent omitted tree headers).
        // Every directory must be the ancestor of some recursive entry.
        if(!directories.SetEquals(explicitDirectories.Keys))throw Unavailable();
        return new(files,explicitDirectories);
    }


    // Names and Git tree object IDs only. No migration blobs, SQL or EF are
    // read/executed. Full tree metadata catches case aliases at any parent.
    internal IReadOnlyDictionary<string,string> ReadMigrationTree(string commit)
    {
        const string directory="src/RAC.Infrastructure/Migrations";
        var paths=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var raw=Text(Run(["ls-tree","--full-tree","-r","-z",commit],MaximumTreeBytes));
        if(raw.Length==0||raw[^1]!='\0')throw Unavailable();
        var entries=raw.Split('\0');
        if(entries.Length-1>MaximumEntries)throw Unavailable();
        foreach(var entry in entries.SkipLast(1))
        {
            var separator=entry.IndexOf('\t');
            if(separator<=0)throw Unavailable();
            var path=entry[(separator+1)..];
            if(!path.StartsWith(directory+"/",StringComparison.OrdinalIgnoreCase)&&
                !string.Equals(path,directory,StringComparison.OrdinalIgnoreCase))continue;
            var header=entry[..separator].Split(' ');
            if(!path.StartsWith(directory+"/",StringComparison.Ordinal)||
                header.Length!=3||header[0]!="100644"||header[1]!="blob"||
                !IsObjectId(header[2])||!paths.TryAdd(path[(directory.Length+1)..],header[2])||
                paths.Count>1025)throw Unavailable();
        }
        return paths;
    }
    internal Projection Read(string commit,string[] known)
    {
        var expected=new HashSet<string>(known,StringComparer.Ordinal){"RAC.slnx"};
        var permittedExtensions=new HashSet<string>(ExtensionNames,StringComparer.Ordinal);
        foreach(var path in known)
            for(var dir=path[..path.LastIndexOf('/')];dir.Length>0;)
            {
                foreach(var name in ExtensionNames)permittedExtensions.Add(dir+"/"+name);
                var split=dir.LastIndexOf('/');dir=split<0?"":dir[..split];
            }
        var paths=new Dictionary<string,string>(StringComparer.Ordinal);
        var extensions=new SortedSet<string>(StringComparer.Ordinal);
        var raw=Text(Run(["ls-tree","--full-tree","-r","-z",commit,"--","RAC.slnx",..ExtensionNames,"src","tests","tools"],MaximumTreeBytes));
        if(raw.Length==0||raw[^1]!='\0')throw Unavailable();
        var entries=raw.Split('\0');
        if(entries.Length-1>MaximumEntries)throw Unavailable();
        foreach(var entry in entries.SkipLast(1))
        {
            var separator=entry.IndexOf('\t');
            if(separator<=0)throw Unavailable();
            var header=entry[..separator].Split(' ');
            var path=entry[(separator+1)..];
            // A gitlink/symlink may conceal metadata, even if not named .csproj.
            // Refuse the tree rather than open, follow or report its target.
            if(header.Length!=3||header[0] is not ("100644" or "100755")||
                header[1]!="blob"||!IsObjectId(header[2]))throw Unavailable();
            if(expected.Contains(path))
            {
                if(!paths.TryAdd(path,header[2]))throw Unavailable();
            }
            else if(permittedExtensions.Contains(path))
            {
                if(!extensions.Add(path))throw Unavailable();
            }
            else if(path.EndsWith(".csproj",StringComparison.OrdinalIgnoreCase)||
                path.EndsWith(".fsproj",StringComparison.OrdinalIgnoreCase)||
                path.EndsWith(".vbproj",StringComparison.OrdinalIgnoreCase)||
                string.Equals(path,"RAC.slnx",StringComparison.OrdinalIgnoreCase)||
                ExtensionNames.Any(name=>string.Equals(path.Split('/')[^1],name,StringComparison.OrdinalIgnoreCase)))
                throw Unavailable();
        }
        if(paths.Count!=expected.Count)throw Unavailable();

        // Only allowlisted blob IDs, never caller-supplied paths. Size-check
        // before reading payloads; deduplicate identical blobs.
        var ids=paths.Values.Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        var input=Encoding.ASCII.GetBytes(string.Join('\n',ids)+"\n");
        var checks=Text(Run(["cat-file","--batch-check"],MaximumHeaderBytes,input)).Split('\n');
        if(checks.Length!=ids.Length+1||checks[^1]!="")throw Unavailable();
        var sizes=new int[ids.Length];
        int maximum=MaximumHeaderBytes;
        for(int i=0;i<ids.Length;i++)
        {
            sizes[i]=Header(checks[i].TrimEnd('\r'),ids[i]);
            if(sizes[i] is <1 or >ImprovementBoundedFile.MaximumBytes)throw Unavailable();
            maximum=checked(maximum+sizes[i]+1);
        }
        var bytes=Run(["cat-file","--batch"],maximum,input);
        var byId=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        int offset=0;
        for(int i=0;i<ids.Length;i++)
        {
            var newline=Array.IndexOf(bytes,(byte)'\n',offset,Math.Min(128,bytes.Length-offset));
            if(newline<offset)throw Unavailable();
            if(Header(Text(bytes.AsSpan(offset,newline-offset)).TrimEnd('\r'),ids[i])!=sizes[i])
                throw Unavailable();
            offset=newline+1;
            if(bytes.Length-offset<=sizes[i]||bytes[offset+sizes[i]]!=(byte)'\n')throw Unavailable();
            var blob=bytes.AsSpan(offset,sizes[i]).ToArray();
            // Existing parser accepts UTF-8 XML; allow its optional leading BOM
            // but reject malformed encoding, embedded NUL or stray BOM.
            var xml=Text(blob);
            if(xml.Contains('\0')||xml.TrimStart('\uFEFF').Contains('\uFEFF')||
                (xml.Length>1&&xml[0]=='\uFEFF'&&xml[1]=='\uFEFF'))throw Unavailable();
            byId.Add(ids[i],blob);
            offset+=sizes[i]+1;
        }
        if(offset!=bytes.Length)throw Unavailable();
        return new(paths.ToDictionary(x=>x.Key,x=>byId[x.Value],StringComparer.Ordinal),extensions.ToArray());
    }

    private static int Header(string header,string id)
    {
        var parts=header.Split(' ');
        if(parts.Length!=3||parts[0]!=id||parts[1]!="blob"||
            !int.TryParse(parts[2],NumberStyles.None,CultureInfo.InvariantCulture,out var length))
            throw Unavailable();
        return length;
    }

    private byte[] Run(string[] arguments,int maximum,byte[]? input=null)=>
        RunAsync(arguments,maximum,input).GetAwaiter().GetResult();

    private async Task<byte[]> RunAsync(string[] arguments,int maximum,byte[]? input)
    {
        ct.ThrowIfCancellationRequested();
        var start=new ProcessStartInfo(git)
        {
            WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
        };
        // Keep only runtime essentials, never inherited provider/credential or
        // Git override variables. Repo config is not surfaced; all commands are
        // local metadata reads and protocol use is explicitly denied.
        start.Environment.Clear();
        foreach(var key in new[]{"SystemRoot","WINDIR","PATH","TEMP","TMP","TMPDIR"})
            if(Environment.GetEnvironmentVariable(key) is {Length:>0} value)start.Environment[key]=value;
        var device=OperatingSystem.IsWindows()?"NUL":"/dev/null";
        start.Environment["GIT_CONFIG_NOSYSTEM"]="1";
        start.Environment["GIT_CONFIG_GLOBAL"]=device;
        start.Environment["GIT_CONFIG_SYSTEM"]=device;
        start.Environment["GIT_TERMINAL_PROMPT"]="0";
        start.Environment["GIT_OPTIONAL_LOCKS"]="0";
        start.Environment["GIT_NO_REPLACE_OBJECTS"]="1";
        start.Environment["GIT_NO_LAZY_FETCH"]="1";
        start.Environment["GIT_ALLOW_PROTOCOL"]="";
        start.Environment["GIT_PROTOCOL_FROM_USER"]="0";
        start.Environment["LC_ALL"]="C";
        foreach(var arg in new[]{"--no-replace-objects","-c","protocol.allow=never","-c","core.hooksPath="+device}.Concat(arguments))
            start.ArgumentList.Add(arg);
        using var process=new Process{StartInfo=start};
        try
        {
            if(!process.Start())throw Unavailable();
            var output=ReadBoundedAsync(process.StandardOutput.BaseStream,maximum,ct);
            var error=ReadBoundedAsync(process.StandardError.BaseStream,MaximumErrorBytes,ct);
            var send=SendAsync(process,input,ct);
            await Task.WhenAll(output,error,send,process.WaitForExitAsync(ct));
            if(process.ExitCode!=0)throw Unavailable();
            return await output;
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            try{if(!process.HasExited){process.Kill(entireProcessTree:true);process.WaitForExit(2000);}}
            catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            throw Unavailable();
        }
    }

    private static async Task SendAsync(Process p,byte[]? input,CancellationToken ct)
    {
        try{if(input is not null)await p.StandardInput.BaseStream.WriteAsync(input,ct);}
        finally{p.StandardInput.Close();}
    }

    private async Task<byte[]> ReadBoundedAsync(Stream stream,int cap,CancellationToken ct)
    {
        using var result=new MemoryStream();
        var buffer=new byte[8192];
        while(true)
        {
            var read=await stream.ReadAsync(buffer,ct);
            if(read==0)return result.ToArray();
            if(Interlocked.Add(ref remainingOutputBytes,-read)<0||result.Length+read>cap)throw Unavailable();
            result.Write(buffer,0,read);
        }
    }

    private static string FindGit(string root)
    {
        var candidates=new List<string>();
        if(OperatingSystem.IsWindows())
        {
            var programFiles=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if(programFiles.Length>0)candidates.Add(Path.Combine(programFiles,"Git","cmd","git.exe"));
        }
        var executable=OperatingSystem.IsWindows()?"git.exe":"git";
        foreach(var entry in (Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var dir=entry.Trim('"');
                if(Path.IsPathFullyQualified(dir))candidates.Add(Path.Combine(dir,executable));
            }
            catch(ArgumentException){}
        }
        foreach(var candidate in candidates)
        {
            try
            {
                var full=Path.GetFullPath(candidate);
                if(Within(root,full)||!File.Exists(full)||
                    (File.GetAttributes(full)&(FileAttributes.ReparsePoint|FileAttributes.Device))!=0||
                    !MasterArchitectureGuard.SafeRoot(Path.GetDirectoryName(full)!))continue;
                return full;
            }
            catch(Exception error) when(error is IOException or UnauthorizedAccessException or ArgumentException){}
        }
        throw Unavailable();
    }

    private static string Text(ReadOnlySpan<byte> bytes)
    {
        try{return StrictUtf8.GetString(bytes);}
        catch(DecoderFallbackException){throw Unavailable();}
    }
    private static InvalidDataException Unavailable()=>new("Metadados Git locais indisponiveis ou inseguros.");
}

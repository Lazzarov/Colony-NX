using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class GamePatch
{
    // No method bodies are replaced. Each entry describes one call site, with
    // its original stack shape and instruction offset in the pinned IL.
    const string GetName="System.String System.IO.FileSystemInfo::get_Name()";
    const string Adapter="Nx.Game.ColonyFiles";
    static readonly (string type,string method,int count,int offset,string source,string target)[] SaveSites={
        ("Verse.GenFilePaths","get_SavedGamesFolderPath",3,5,
            "System.String Verse.GenFilePaths::FolderUnderSaveData(System.String)","Folder"),
        ("Verse.GenFilePaths","FilePathForSavedGame",6,16,
            "System.String System.IO.Path::Combine(System.String,System.String)","Combine"),
        ("Verse.GameDataSaveLoader","SaveGame",32,52,
            "System.Void Verse.SafeSaver::Save(System.String,System.String,System.Action,System.Boolean)","Write"),
        ("Verse.GameDataSaveLoader","LoadGame",5,1,GetName,"Name"),
        ("Verse.SaveFileInfo",".ctor",17,26,GetName,"Name"),
        ("Verse.SaveGameFilesUtility/<>c","<SavedGameNamedExists>b__1_0",4,1,GetName,"Name"),
        ("Verse.SaveGameFilesUtility/<>c","<GetAutostartSaveFile>b__3_0",8,1,GetName,"Name"),
        ("RimWorld.NamePlayerFactionDialogUtility/<>c__DisplayClass2_0","<Named>b__1",7,1,GetName,"Name"),
        ("RimWorld.Dialog_FileList","DoWindowContents",306,528,GetName,"Name")
    };

    static bool SaveCall(MethodDefinition method,Instruction original,Instruction changed)
    {
        if (changed.OpCode!=OpCodes.Call || changed.Operand is not MethodReference target ||
            target.DeclaringType.FullName!=Adapter || target.DeclaringType.Scope.Name!="Nx.Game" ||
            target.HasThis || original.Offset!=changed.Offset || original.Operand is not MethodReference input)
            return false;
        var site=SaveSites.SingleOrDefault(x=>x.type==method.DeclaringType.FullName &&
            x.method==method.Name && x.count==method.Body.Instructions.Count && x.offset==original.Offset);
        if (site.source!=input.FullName || site.target!=target.Name ||
            original.OpCode!=(site.source==GetName ? OpCodes.Callvirt : OpCodes.Call) ||
            target.ReturnType.FullName!=input.ReturnType.FullName) return false;
        var args=input.Parameters.Select(p=>p.ParameterType.FullName);
        if (input.HasThis) args=new[]{input.DeclaringType.FullName}.Concat(args);
        return args.SequenceEqual(target.Parameters.Select(p=>p.ParameterType.FullName));
    }

    static void SavePaths(ModuleDefinition a,string output)
    {
        using var platform=ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(output),"Nx.Game.dll"));
        var adapter=platform.GetType(Adapter);
        foreach (var site in SaveSites) {
            var m=a.GetType(site.type).Methods.Single(x=>x.Name==site.method && x.HasBody &&
                x.Body.Instructions.Count==site.count);
            var old=m.Body.Instructions.Single(i=>i.Offset==site.offset);
            var dest=adapter.Methods.Single(x=>x.IsPublic && x.IsStatic && x.Name==site.target);
            var call=Instruction.Create(OpCodes.Call,a.ImportReference(dest));
            call.Offset=old.Offset;
            Check(SaveCall(m,old,call),"Colony path ABI "+site.type+"."+site.method);
            old.OpCode=call.OpCode;
            old.Operand=call.Operand;
        }
    }
}

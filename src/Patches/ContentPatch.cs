using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class GamePatch
{
    static void ClearRange(MethodDefinition method,int from,int end)
    {
        var items=method.Body.Instructions.Where(i=>i.Offset>=from && i.Offset<end).ToArray();
        Check(items.First().Offset==from && items.Last().Next.Offset==end,"Content patch bounds");
        foreach (var i in items) {
            i.OpCode=OpCodes.Nop;
            i.Operand=null;
        }
    }

    static void ReadAssets(ModuleDefinition a,string output)
    {
        const string pack="Waylith.Assets.AssetPack";
        var open=Method(a,pack,"TryOpen",pack,1);
        var init=Method(a,pack,".ctor","System.Void",5);
        var close=Method(a,pack,"Dispose","System.Void");
        var read=Method(a,pack,"Mapped","System.ReadOnlySpan`1<System.Byte>",2);
        var trim=Method(a,pack,"DropResidentPages","System.Void");
        var file=init.DeclaringType.Fields.Single(f=>f.Name=="handle" &&
            f.FieldType.FullName=="Microsoft.Win32.SafeHandles.SafeFileHandle");
        var length=init.DeclaringType.Fields.Single(f=>f.Name=="length" && f.FieldType.FullName=="System.Int64");
        static bool Calls(MethodDefinition m,int offset,string name) =>
            m.Body.Instructions.Any(i=>i.Offset==offset && i.Operand is MethodReference r && r.Name==name);
        Check(open.Body.Instructions.Count==74 && Calls(open,38,"CreateFromFile") && Calls(open,50,"CreateViewAccessor") &&
              Calls(open,66,"ReadCentralDirectory") && init.Body.Instructions.Count==41 && Calls(init,66,"AcquirePointer") &&
              Calls(init,80,"GetLength") && close.Body.Instructions.Count==23 && Calls(close,30,"ReleasePointer") &&
              Calls(close,63,"Dispose") && read.Body.Instructions.Count==29 && Calls(read,7,"ThrowIf") &&
              read.Parameters[0].ParameterType.FullName=="System.Int64" && read.Parameters[1].ParameterType.FullName=="System.Int32" &&
              trim.Body.Instructions.Count==30 && Calls(trim,62,"madvise"),"Asset pack revision");

        // Leave the original handle, central directory, CRC, aliases, codec and bounds checks
        // in place. Null map/view locals are already valid on the original failure path.
        ClearRange(open,31,61);
        ClearRange(init,59,78);
        ClearRange(close,16,57);
        using var platform=ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(output),"Nx.Game.dll"));
        var fetch=Method(platform,"Nx.Game.AssetReads","Read",read.ReturnType.FullName,4);
        var release=Method(platform,"Nx.Game.AssetReads","Release","System.Void",1);
        var il=read.Body.GetILProcessor();
        var ops=read.Body.Instructions;
        Check(ops.Single(i=>i.Offset==44).OpCode==OpCodes.Ldarg_0,"Read branch target");
        while (ops.Last().Offset>44) il.Remove(ops.Last());
        il.Emit(OpCodes.Ldfld,file);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld,length);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Call,a.ImportReference(fetch));
        il.Emit(OpCodes.Ret);
        il=NewBody(trim);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld,file);
        il.Emit(OpCodes.Call,a.ImportReference(release));
        il.Emit(OpCodes.Ret);
        il=close.Body.GetILProcessor();
        var position=close.Body.Instructions.Single(i=>i.Offset==57);
        il.InsertBefore(position,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(position,il.Create(OpCodes.Ldfld,file));
        il.InsertBefore(position,il.Create(OpCodes.Call,a.ImportReference(release)));

        // A compressed stream may outlive its ReadOnlySpan. Ask the normal audio path
        // to retain its own copy, just as it does for a non-mapped archive entry.
        var sound=Method(a,"Waylith.Audio.MiniAudio.MiniAudioBackend","LoadSound","Waylith.Audio.IAudioSound",2);
        var flag=sound.Body.Instructions.Single(i=>i.Offset==31);
        Check(sound.Body.Instructions.Count==46 && Calls(sound,3,"TryGetStoredFile") && Calls(sound,32,"LoadSound") &&
              flag.OpCode==OpCodes.Ldc_I4_1 && flag.Next.Operand is MethodReference load &&
              load.Parameters.Count==4 && load.Parameters[3].Name=="mappedMemory","Stored stream lifetime");
        flag.OpCode=OpCodes.Ldc_I4_0;
    }

    static void CompactTextureCache(ModuleDefinition a,string output)
    {
        const string type="Waylith.Rendering.TextureCacheStore";
        var pool=Method(a,type,"NewBufferPool","System.Buffers.ArrayPool`1<System.Byte>").Body.Instructions;
        var queued=Method(a,type,"StoreLater","System.Boolean",5).Body.Instructions;
        var keyed=Method(a,type,"StoreKeyed","System.Threading.Tasks.Task",2).Body.Instructions;
        var limit=queued.Single(i=>i.Offset==193);
        Check(pool.Count==4 && pool[0].OpCode==OpCodes.Ldc_I4 && (int)pool[0].Operand==(64<<20) &&
              pool[2].Operand is MethodReference create && create.Name=="Create" &&
              queued.Count==142 && limit.OpCode==OpCodes.Ldc_I4 && (int)limit.Operand==(256<<20) &&
              keyed.Count==30 && keyed[^2].Offset==72 && keyed[^2].OpCode==OpCodes.Call &&
              keyed[^2].Operand is MethodReference run &&
              run.FullName=="System.Threading.Tasks.Task System.Threading.Tasks.Task::Run(System.Action)" &&
              keyed[^6].OpCode==OpCodes.Endfinally && keyed[^1].OpCode==OpCodes.Ret,"Cache scheduling ABI");
        // Cap retained scratch space, not the size of an image. ArrayPool still
        // services larger requests and the original BC7 and file codecs stay intact.
        pool[0].Operand=1<<20;
        limit.Operand=16<<20;
        using var platform=ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(output),"Nx.Game.dll"));
        var write=Method(platform,"Nx.Game.TextureCache","WritePage","System.Threading.Tasks.Task",1);
        Check(write.IsStatic && write.Parameters[0].ParameterType.FullName=="System.Action","Cache callback ABI");
        keyed[^2].Operand=a.ImportReference(write);

        var replace=Method(platform,"Nx.Game.TextureCache","Move","System.Void",3);
        foreach (var (owner,name,result,args,count,offset) in new[]{
            ("Waylith.Runtime.CacheFileWriter","Write","System.Void",2,23,44),
            ("Waylith.Hardware.GpuPerformanceProfileStore","Save","System.Void",2,106,212),
            (type+"/Pack","CompactIfMostlyGarbage","System.Int64",0,273,465)}) {
            var code=Method(a,owner,name,result,args).Body.Instructions;
            var op=code.Single(i=>i.Offset==offset);
            Check(code.Count==count && op.OpCode==OpCodes.Call && op.Previous.OpCode==OpCodes.Ldc_I4_1 &&
                  op.Next.OpCode==OpCodes.Leave_S && op.Operand is MethodReference api &&
                  api.FullName=="System.Void System.IO.File::Move(System.String,System.String,System.Boolean)" &&
                  replace.IsStatic && replace.Parameters.Select(p=>p.ParameterType.FullName)
                    .SequenceEqual(api.Parameters.Select(p=>p.ParameterType.FullName)),
                  "Cache replacement ABI "+owner);
            op.Operand=a.ImportReference(replace);
        }
    }

    static void CacheIdentity(ModuleDefinition a)
    {
        // This is the build tag of the original offline compiler for the pinned pack.
        // Never load a compiler DLL to discover its identity on the target. An actual
        // compile request still takes the original path and fails if Slang is absent.
        var method=Method(a,"Waylith.Rendering.RuntimeShaderCompiler/<>c","<.cctor>b__67_0","System.String");
        var query=method.Body.Instructions.Single(i=>i.Offset==46);
        Check(method.Body.Instructions.Count==18 && query.Operand is MethodReference call &&
              call.FullName=="System.String Brutal.SlangApi.Slang::GetBuildTagString()","Shader cache identity");
        query.OpCode=OpCodes.Ldstr;
        query.Operand="2026.19";
    }
}

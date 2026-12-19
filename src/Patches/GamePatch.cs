using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Only ever write to the directory of a fresh, private build. The digest check precedes parsing.
public static partial class GamePatch
{
    static void Check(bool ok,string reason)
    {
        if (!ok) throw new InvalidDataException(reason);
    }
    static MethodDefinition Method(ModuleDefinition a,string type,string name,string result,int args=0)
    {
        var m=a.GetType(type)?.Methods.SingleOrDefault(x=>x.Name==name && x.Parameters.Count==args);
        Check(m!=null && m.HasBody && m.ReturnType.FullName==result,"Unexpected method "+type+"."+name);
        return m;
    }
    static MethodReference Ref(ModuleDefinition a,string signature) =>
        (MethodReference)a.GetMemberReferences().Single(x=>x.FullName==signature);
    static ILProcessor NewBody(MethodDefinition m)
    {
        m.Body=new MethodBody(m);
        return m.Body.GetILProcessor();
    }

    static void Profile(ModuleDefinition a)
    {
        var entry=Method(a,"RimWorldWaylith.Program","Main","System.Int32",1);
        Check(a.EntryPoint==entry && entry.IsStatic && entry.Parameters[0].ParameterType.FullName=="System.String[]",
              "CLI entry signature");
        // ResolveEarlyLogRoot and the old Unity log cleanup also use this path. The command-line
        // savedatafolder option alone does not isolate those operations from the owner's profile.
        var root=Method(a,"RimWorldWaylith.Bootstrap","ResolvePersistentDataRoot","System.String");
        Check(root.IsStatic && root.Body.Instructions.Count==36,"Profile root revision");
        var il=NewBody(root);
        il.Emit(OpCodes.Call,Ref(a,"System.String System.AppContext::get_BaseDirectory()"));
        il.Emit(OpCodes.Ldstr,"Profile");
        il.Emit(OpCodes.Call,Ref(a,"System.String System.IO.Path::Combine(System.String,System.String)"));
        il.Emit(OpCodes.Ret);
    }

    static void ConnectControls(ModuleDefinition a,string output)
    {
        using var platform=ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(output),"Nx.Game.dll"));
        var pump=Method(platform,"Nx.Game.GameInput","Pump","System.Void",2);
        var poll=Method(a,"RimWorldWaylith.Bootstrap","OnPrePollEvents","System.Void",1);
        var ready=poll.DeclaringType.Fields.Single(f=>f.Name=="_bootCompleteRaised" && f.IsStatic);
        var getWindow=Ref(a,"Waylith.Windowing.IWindow Waylith.EngineApplication::get_Window()");
        Check(poll.IsStatic && poll.Body.Instructions.Count==18 &&
              poll.Parameters[0].ParameterType.FullName==getWindow.DeclaringType.FullName,"Input poll ABI");
        var il=poll.Body.GetILProcessor();
        var first=poll.Body.Instructions[0];
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first,il.Create(OpCodes.Callvirt,getWindow));
        il.InsertBefore(first,il.Create(OpCodes.Ldsfld,ready));
        il.InsertBefore(first,il.Create(OpCodes.Call,a.ImportReference(pump)));
    }

    static void PortableClock(ModuleDefinition a)
    {
        const string clock="Waylith.Profiling.ProfilerClock";
        var sample=Method(a,clock,"GetTimestamp","System.Int64");
        var original=sample.Body.Instructions;
        Check(original.Count==27 && original[^2].Operand is MethodReference fallback &&
              fallback.FullName=="System.Int64 System.Diagnostics.Stopwatch::GetTimestamp()","Clock fallback");
        var stamp=(MethodReference)original[^2].Operand;
        // The engine itself uses Stopwatch.Frequency when the hardware counter is not selected.
        var init=Method(a,clock,".cctor","System.Void").Body.Instructions;
        Check(init[0].Operand is MethodReference decision && decision.Name=="HasInvariantTimeStampCounter" &&
              init[1].Operand is FieldReference field && field.Name=="UsesTimeStampCounter","Clock selector");
        init[0].OpCode=OpCodes.Ldc_I4_0;
        init[0].Operand=null;
        var il=NewBody(sample);
        il.Emit(OpCodes.Call,stamp);
        il.Emit(OpCodes.Ret);
    }

    static void DeferModRuntime(ModuleDefinition a)
    {
        var boot=Method(a,"RimWorldWaylith.Bootstrap","Initialize","System.Void",1);
        var instructions=boot.Body.Instructions;
        var install=instructions.Single(i=>i.Operand is MethodReference r && r.Name=="Install" &&
            r.DeclaringType.FullName=="RimWorldWaylith.PrepatcherCompat");
        var pending=instructions.Single(i=>i.Operand is MethodReference r && r.Name=="ApplyPendingAtFrameBoundary");
        var process=instructions.Single(i=>i.Operand is MethodReference r && r.Name=="ProcessModAssemblies");
        Check(install.OpCode==OpCodes.Call && install.Offset==269 && pending.OpCode==OpCodes.Ldftn &&
              pending.Offset==237 && process.OpCode==OpCodes.Ldftn && process.Offset==284,"Mod hooks moved");
        var original=(MethodReference)process.Operand;
        var update=(MethodReference)pending.Operand;
        var list=(GenericInstanceType)original.Parameters.Single().ParameterType;
        Check(list.FullName=="System.Collections.Generic.IReadOnlyList`1<System.Reflection.Assembly>" &&
              !original.HasThis && !update.HasThis && !update.HasParameters,"Mod callback ABI");
        // PrepatcherCompat.ProcessModAssemblies already calls Install. No framework-specific
        // field injector or frame callback is needed while there are no mod assemblies.
        var host=boot.DeclaringType;
        var live=new FieldDefinition("NxModRuntimeActive",FieldAttributes.Private|FieldAttributes.Static,a.TypeSystem.Boolean);
        host.Fields.Add(live);
        MethodDefinition Hook(string name) {
            var h=new MethodDefinition(name,MethodAttributes.Private|MethodAttributes.Static,a.TypeSystem.Void);
            host.Methods.Add(h);
            return h;
        }
        var bind=Hook("NxOnModAssemblies");
        bind.Parameters.Add(new ParameterDefinition(list));
        var collection=new GenericInstanceType(a.GetTypeReferences().Single(t=>
            t.FullName=="System.Collections.Generic.IReadOnlyCollection`1"));
        collection.GenericArguments.Add(list.GenericArguments[0]);
        var count=new MethodReference("get_Count",a.TypeSystem.Int32,collection){HasThis=true};
        var il=bind.Body.GetILProcessor();
        var end=il.Create(OpCodes.Ret);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Callvirt,count);
        il.Emit(OpCodes.Brfalse,end);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call,original);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Stsfld,live);
        il.Append(end);
        var poll=Hook("NxOnModFrame");
        il=poll.Body.GetILProcessor();
        end=il.Create(OpCodes.Ret);
        il.Emit(OpCodes.Ldsfld,live);
        il.Emit(OpCodes.Brfalse,end);
        il.Emit(OpCodes.Call,update);
        il.Append(end);
        install.OpCode=OpCodes.Nop;
        install.Operand=null;
        process.Operand=bind;
        pending.Operand=poll;
    }

    static void OptionalProfiling(ModuleDefinition a)
    {
        const string instrument="Waylith.Profiling.Instrumentation.ProfilerInstrumentation";
        var features=Method(a,instrument,".cctor","System.Void").Body.Instructions;
        Check(features.Count==32 && features[0].Operand is MethodReference feature &&
              feature.FullName=="System.Boolean WaylithClr.MethodBodyUpdater::get_IsSupported()" &&
              features[1].Operand is FieldReference supported && supported.Name=="IsSupported","Instrumentation switch");
        features[0].OpCode=OpCodes.Ldc_I4_0;
        features[0].Operand=null;
        // The unsupported branch creates and returns an empty pending queue. Keep that real queue
        // and avoid compiling references to the WaylithCLR-only transform event signatures.
        var listen=a.GetType(instrument).Methods.Single(m=>m.Name=="SubscribeToMetadataUpdates");
        var ops=listen.Body.Instructions;
        var queue=ops.Single(i=>i.Operand is MethodReference factory &&
            factory.Name==".ctor" && factory.DeclaringType.FullName==listen.ReturnType.FullName);
        Check(ops.Count==24 && queue.OpCode==OpCodes.Newobj && ops.Count(i=>i.Operand is MethodReference m &&
              m.DeclaringType.FullName=="WaylithClr.MethodBodyTransformer")==2,"Metadata update contract");
        var createQueue=NewBody(listen);
        createQueue.Emit(OpCodes.Newobj,(MethodReference)queue.Operand);
        createQueue.Emit(OpCodes.Ret);
        const string profiler="Waylith.Profiling.FrameProfiler",worker="Waylith.Profiling.ProfilerWorker";
        var ctor=Method(a,profiler,".cctor","System.Void").Body.Instructions;
        foreach (var id in new[]{"AllocationTrackingSupported","RuntimePausesSupported"}) {
            var set=ctor.Single(i=>i.OpCode==OpCodes.Stsfld && i.Operand is FieldReference f && f.Name==id);
            Check(set.Previous.OpCode==OpCodes.Ldc_I4_1,"Profiler capability "+id);
            set.Previous.OpCode=OpCodes.Ldc_I4_0;
        }
        // Keep the frame profiler. Never manufacture allocation events or pause samples on a CLR
        // that does not publish them. Reject an explicit request for per-object instrumentation.
        var reason=Ref(a,"System.Void System.NotSupportedException::.ctor(System.String)");
        var sync=Method(a,profiler,"SyncAllocationSubscription","System.Void");
        Check(sync.Body.Instructions.Count(i=>i.Operand is MethodReference m &&
              m.DeclaringType.FullName=="WaylithClr.SelfProfiler")==2,"Subscription ABI");
        var il=NewBody(sync);
        var done=il.Create(OpCodes.Ret);
        il.Emit(OpCodes.Ldsfld,a.GetType(profiler).Fields.Single(f=>f.Name=="allocationTracking"));
        il.Emit(OpCodes.Brfalse,done);
        il.Emit(OpCodes.Ldstr,"This runtime does not expose object allocation callbacks.");
        il.Emit(OpCodes.Newobj,reason);
        il.Emit(OpCodes.Throw);
        il.Append(done);

        var pause=Method(a,worker,"DrainRuntimePauses","System.Void");
        var loop=Method(a,worker,"WorkerLoop","System.Void");
        var drain=loop.Body.Instructions.Single(i=>i.OpCode==OpCodes.Call && i.Operand==pause);
        Check(!pause.HasThis && !pause.HasParameters,"Pause callback ABI");
        // Only the optional drain is omitted. Preserve the loop, timings, queue and GC counters.
        drain.OpCode=OpCodes.Nop;
        drain.Operand=null;
        var field=a.GetType(worker).Fields.Single(f=>f.Name=="PauseDrainScratch");
        Check(field.FieldType.FullName=="WaylithClr.SelfProfiler/RuntimePause[]","Pause buffer type");
        var store=Method(a,worker,".cctor","System.Void").Body.Instructions.Single(i=>i.OpCode==OpCodes.Stsfld && i.Operand==field);
        Check(store.Previous.OpCode==OpCodes.Newarr && store.Previous.Previous.OpCode.Code.ToString().StartsWith("Ldc_I4"),
              "Pause buffer init");
        foreach (var i in new[]{store.Previous.Previous,store.Previous,store}) {
            i.OpCode=OpCodes.Nop; i.Operand=null;
        }
        a.GetType(worker).Fields.Remove(field);
        a.GetType(worker).Methods.Remove(pause);
    }

    public static void Rewrite(string input,string output)
    {
        string file=Path.GetFileName(input);
        string pin=file switch {
            "Assembly-CSharp.dll"=>"2cb3c7a43d312f988864d2e8fc17a4e998764bf5fabc67d4c30c8a894c0d9cd9",
            "RimWorld.dll"=>"fba883be5f2441f0b6a173194aeefc3f908c3a0da254070703a85299e56e4b76",
            "com.rlabrecque.steamworks.net.dll"=>"9ef637d46e4d37f1e05825fbd031f688d6c128168c5f6a7ed6121d994d3957d2",
            "Waylith.dll"=>"c412b83a658dd46bf32ccb894f4e83e9d3c00bfd2aab91f91853faafada6fc00",
            "Waylith.Windowing.dll"=>"ff9cc6adc601ba416fb8c50fed6e02d2b1403487dbb1247eab0c75eee3bd344e",
            "Brutal.Core.Common.dll"=>"9e20079ff86778fbe32f779599177566a4ec1f6cd07dafc9b470bbaf010e92cd",
            "Brutal.Vulkan.dll"=>"a601dd9c718dc87b8a43f6e7cd23162e840005b713ea3f0f2ee929ce28b91db3",
            _=>throw new InvalidDataException("Unknown input image")
        };
        Check(!File.Exists(output) && Path.GetFileName(output)==file,"New output required");
        using var source=File.OpenRead(input);
        Check(Convert.ToHexStringLower(SHA256.HashData(source))==pin,"Unexpected game revision");
        source.Position=0;
        using var resolver=new DefaultAssemblyResolver();
        foreach (string dir in resolver.GetSearchDirectories()) resolver.RemoveSearchDirectory(dir);
        resolver.AddSearchDirectory(Path.GetDirectoryName(input));
        using var a=ModuleDefinition.ReadModule(source,new ReaderParameters{AssemblyResolver=resolver});
        Check(a.Name==file && a.Attributes==ModuleAttributes.ILOnly && !a.Assembly.Name.HasPublicKey &&
              a.Assembly.Modules.Count==1,"Expected a single, unsigned-name IL module");
        if (file=="RimWorld.dll") {
            Check(a.Assembly.Name.Version==new Version(1,7,5021,1365),"Application version");
            Profile(a);
            DeferModRuntime(a);
            ConnectControls(a,output);
            PlatformRoot(a);
            OmitDesktopSteamHooks(a);
            GuardEntry(a,output);
        }
        if (file=="Brutal.Core.Common.dll") {
            HorizonFamily(a);
        }
        if (file=="Waylith.dll") {
            PortableClock(a);
            OptionalProfiling(a);
            FrameSleep(a,output);
            HorizonLifetime(a,output);
            ForegroundTime(a,output);
            MeshPipelines(a,output);
            Presentation(a,output);
            FrameCosts(a,output);
            PlatformWindow(a);
            ReadAssets(a,output);
            CacheIdentity(a);
            CompactTextureCache(a,output);
        }
        if (file=="Assembly-CSharp.dll") {
            PlatformServices(a,output);
            PlatformSteamNotice(a,output);
            OmitWorkshopMenus(a);
            SavePaths(a,output);
            XmlFiles(a,output);
            GameplayHooks(a,output);
        }
        if (file=="Waylith.Windowing.dll") SurfaceBridge(a,output);
        if (file=="Brutal.Vulkan.dll") StaticVulkan(a,output);
        if (file=="RimWorld.dll" || file=="com.rlabrecque.steamworks.net.dll") {
            Check(a.Architecture==TargetArchitecture.AMD64,"Unexpected architecture");
            a.Architecture=TargetArchitecture.I386;
            a.Attributes=ModuleAttributes.ILOnly;
        }
        using (var stream=new FileStream(output,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
            a.Write(stream,new WriterParameters{DeterministicMvid=true,Timestamp=0});
        using var result=ModuleDefinition.ReadModule(output,new ReaderParameters{AssemblyResolver=resolver});
        Check(result.Assembly.Name.FullName==a.Assembly.Name.FullName && result.Architecture==a.Architecture &&
              result.Attributes==a.Attributes && result.EntryPoint?.FullName==a.EntryPoint?.FullName &&
              result.Resources.Count==a.Resources.Count,"Output identity or resources");
        if (file=="RimWorld.dll") {
            Check(result.Resources.Any(r=>r.Name=="RimWorld.ico"),"Missing application icon");
            AuditDesktopSteamHooks(result);
        }
        if (file=="Waylith.dll") {
            Check(!result.GetMemberReferences().Any(m=>m.DeclaringType.FullName.StartsWith("WaylithClr.SelfProfiler") ||
                  m.Name=="ReadVirtualCounter" || m.Name=="ReadVirtualCounterSelfSynchronized" || m.Name=="ReadTimeStampCounter"),
                  "Unsupported profiler call survived");
        }
    }
}

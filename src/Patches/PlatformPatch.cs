using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class GamePatch
{
    static void MeshPipelines(ModuleDefinition a,string output)
    {
        using var platform=ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(output),"Nx.Game.dll"));
        const string mesh="Waylith.Rendering.MeshPipelineCache",adapter="Nx.Game.PipelineStore";
        const string handle="Brutal.VulkanApi.VkPipelineCache";
        foreach (var (method,count,offset,name,args) in new[]{
            (".ctor",24,54,"Create",3),("Dispose",23,62,"Destroy",0)}) {
            var m=Method(a,mesh,method,"System.Void",args);
            var old=m.Body.Instructions.Single(i=>i.Offset==offset);
            var replacement=Method(platform,adapter,name,name=="Create"?handle:"System.Void",3);
            Check(!m.IsStatic && !m.Body.HasExceptionHandlers && m.Body.Instructions.Count==count &&
                  old.OpCode==OpCodes.Call && old.Operand is MethodReference api &&
                  api.DeclaringType.FullName=="Brutal.VulkanApi.VkDeviceExtensions" &&
                  api.Name==name+"PipelineCache" && !api.HasThis && replacement.IsStatic &&
                  replacement.ReturnType.FullName==api.ReturnType.FullName &&
                  replacement.Parameters.Select(p=>p.ParameterType.FullName)
                    .SequenceEqual(api.Parameters.Select(p=>p.ParameterType.FullName)),
                  "Unexpected mesh pipeline cache ABI "+name);
            old.Operand=a.ImportReference(replacement);
        }
    }

    static void FrameSleep(ModuleDefinition a,string output)
    {
        // Keep the original deadline, profiler and adaptive spin margin. Only
        // change the final fallback for platforms without a desktop timer.
        using var platform=ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(output),"Nx.Game.dll"));
        var target=Method(platform,"Nx.Game.PlatformServices","SleepForFrame","System.Void",1);
        var sleep=Method(a,"Waylith.PlatformSpecific.FrameSleep","SleepNative","System.Void",1);
        var code=sleep.Body.Instructions;
        var fallback=code.Single(i=>i.Offset==61);
        Check(target.IsStatic && target.Parameters[0].ParameterType.FullName=="System.TimeSpan" &&
              sleep.IsStatic && sleep.Parameters[0].ParameterType.FullName=="System.TimeSpan" &&
              code.Count==27 && !sleep.Body.HasExceptionHandlers && fallback.OpCode==OpCodes.Call &&
              fallback.Operand is MethodReference original &&
              original.FullName=="System.Void System.Threading.Thread::Sleep(System.TimeSpan)" &&
              fallback.Previous.OpCode==OpCodes.Ldarg_0 && fallback.Next.OpCode==OpCodes.Ret,
              "Unexpected frame wait path");
        fallback.Operand=a.ImportReference(target);
    }

    static void ForegroundTime(ModuleDefinition a,string output)
    {
        using var platform=ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(output),"Nx.Game.dll"));
        var adjust=Method(platform,"Nx.Game.GameInput","ActiveFrameSeconds","System.Single",1);
        var frame=Method(a,"Waylith.EngineApplication","BeginFrame","System.Void",2);
        var code=frame.Body.Instructions;
        Check(frame.IsStatic && frame.Parameters.All(p=>p.ParameterType.FullName=="System.Single") &&
              code.Count==8 && !frame.Body.HasExceptionHandlers && code[0].OpCode==OpCodes.Ldarg_0 &&
              code[1].OpCode==OpCodes.Ldarg_1 && code[2].OpCode==OpCodes.Call &&
              code[2].Operand is MethodReference time &&
              time.FullName=="System.Void Waylith.Time::BeginFrame(System.Single,System.Single)" &&
              adjust.IsStatic && adjust.Parameters[0].ParameterType.FullName=="System.Single",
              "Unexpected frame clock ABI");
        var il=frame.Body.GetILProcessor();
        il.InsertAfter(code[0],il.Create(OpCodes.Call,a.ImportReference(adjust)));
    }

    static void Presentation(ModuleDefinition a,string output)
    {
        using var platform=ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(output),"Nx.Game.dll"));
        var presented=Method(platform,"Nx.Game.GamePresentation","Presented","System.Void",1);
        var frame=Method(a,"Waylith.Graphics.WindowRenderContext","PresentFrame","Brutal.VulkanApi.VkResult");
        var code=frame.Body.Instructions;
        var present=code.Single(i=>i.Offset==172);
        Check(code.Count==88 && frame.Body.ExceptionHandlers.Count==2 &&
              present.OpCode==OpCodes.Callvirt && present.Operand is MethodReference call &&
              call.FullName=="Brutal.VulkanApi.VkResult Brutal.VulkanApi.Queue::PresentKHR(Brutal.VulkanApi.VkPresentInfoKHR)" &&
              present.Next.OpCode==OpCodes.Stloc_S && present.Next.Next.OpCode==OpCodes.Leave_S &&
              presented.IsStatic && presented.Parameters[0].ParameterType.FullName=="System.Int32",
              "Unexpected Vulkan present path");
        var il=frame.Body.GetILProcessor();
        var save=present.Next;
        il.InsertBefore(save,il.Create(OpCodes.Dup));
        il.InsertBefore(save,il.Create(OpCodes.Call,a.ImportReference(presented)));
    }

    static void HorizonLifetime(ModuleDefinition a,string output)
    {
        // The application thread already drives Waylith's normal shutdown via
        // appletMainLoop -> GameInput.Pump -> IPlatform.RequestExit. Horizon has
        // no terminal Ctrl+C signal, even when System.Console has redirected I/O.
        const string type="Waylith.Diagnostics.ProcessLifetime";
        foreach (var (name,prefix,offset,count) in new[]{("Hook","add_",12,20),("Dispose","remove_",28,48)}) {
            var m=Method(a,type,name,"System.Void");
            var ops=m.Body.Instructions;
            var call=ops.Single(i=>i.Offset==offset);
            var first=call.Previous.Previous.Previous;
            Check(!m.IsStatic && !m.Body.HasExceptionHandlers && ops.Count==count &&
                  first.OpCode==OpCodes.Ldarg_0 && first.Next.OpCode==OpCodes.Ldftn &&
                  first.Next.Operand is MethodReference handler && handler.DeclaringType.FullName==type &&
                  handler.Name=="OnCancelKeyPress" && call.Previous.OpCode==OpCodes.Newobj &&
                  call.Previous.Operand is MethodReference ctor && ctor.DeclaringType.FullName=="System.ConsoleCancelEventHandler" &&
                  call.OpCode==OpCodes.Call && call.Operand is MethodReference bind &&
                  bind.FullName=="System.Void System.Console::"+prefix+"CancelKeyPress(System.ConsoleCancelEventHandler)",
                  "Console lifetime ABI "+name);
            var sequence=new[]{first,first.Next,call.Previous,call};
            Check(!ops.Any(i=>i.Operand is Instruction target && sequence.Contains(target) ||
                              i.Operand is Instruction[] targets && targets.Any(sequence.Contains)),
                  "Branch into console subscription");
            var il=m.Body.GetILProcessor();
            foreach (var op in sequence) il.Remove(op);
            foreach (var evt in new[]{"ProcessExit","UnhandledException","Unloading"})
                Check(ops.Count(i=>i.Operand is MethodReference r && r.Name==prefix+evt)==1,
                      "Missing lifetime callback "+evt);
        }
        using var platform=ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(output),"Nx.Game.dll"));
        var report=Method(platform,"Nx.Game.PlatformServices","ReportUnhandled","System.Void",1);
        var unhandled=Method(a,type,"OnUnhandledException","System.Void",2);
        var entry=unhandled.Body.Instructions[0];
        Check(report.IsStatic && !unhandled.IsStatic && !unhandled.Body.HasExceptionHandlers &&
              unhandled.Body.Instructions.Count==52 && entry.OpCode==OpCodes.Ldarg_2 &&
              unhandled.Parameters[1].ParameterType.FullName=="System.UnhandledExceptionEventArgs" &&
              report.Parameters[0].ParameterType.FullName==unhandled.Parameters[1].ParameterType.FullName,
              "Unhandled exception ABI");
        var writer=unhandled.Body.GetILProcessor();
        writer.InsertBefore(entry,writer.Create(OpCodes.Ldarg_2));
        writer.InsertBefore(entry,writer.Create(OpCodes.Call,a.ImportReference(report)));
    }

    static void HorizonFamily(ModuleDefinition a)
    {
        var type=a.GetType("Brutal.Platform");
        var family=type.NestedTypes.Single(t=>t.Name=="Family");
        var values=family.Fields.Where(f=>f.IsLiteral).ToArray();
        var current=type.Fields.Single(f=>f.Name=="CurrentFamily" && f.IsStatic);
        var init=Method(a,type.FullName,".cctor","System.Void");
        var ops=init.Body.Instructions;
        Check(family.IsEnum && values.Length==3 && values.Select(f=>f.Name)
            .SequenceEqual(new[]{"Windows","Linux","MacOS"}) &&
            values.Select(f=>(int)f.Constant).SequenceEqual(new[]{0,1,2}) &&
            ops.Count==18 && ops[15].Offset==42 && ops[15].Operand as string=="Unsupported platform" &&
            ops[16].Operand is MethodReference ctor && ctor.DeclaringType.FullName=="System.PlatformNotSupportedException" &&
            ops[17].OpCode==OpCodes.Throw && current.FieldType.FullName==family.FullName,"BRUTAL platform family ABI");
        // libnx and the host replay both select this family. Leave all three desktop comparisons
        // distinct and false. In particular, never select Linux-specific timers or /proc.
        family.Fields.Add(new FieldDefinition("Horizon",values[0].Attributes,family){Constant=3});
        var il=NewBody(init);
        il.Emit(OpCodes.Ldc_I4_3);
        il.Emit(OpCodes.Stsfld,current);
        il.Emit(OpCodes.Ret);
    }

    static void ReturnToHost(MethodDefinition main)
    {
        // A process exit inside Main skips the embedding host's shutdown and
        // the launcher return path. Pass Run's original status back verbatim.
        var ops=main.Body.Instructions;
        var run=ops.Single(i=>i.Offset==630);
        var copy=run.Next;
        var exit=copy.Next;
        Check(main.FullName=="System.Int32 RimWorldWaylith.Program::Main(System.String[])" &&
              ops.Count==179 && !main.Body.HasExceptionHandlers &&
              run.OpCode==OpCodes.Call && run.Operand is MethodReference engine &&
              engine.FullName=="System.Int32 Waylith.EngineApplication::Run(Waylith.EngineApplicationOptions,System.Action`1<Waylith.EngineApplication>)" &&
              copy.OpCode==OpCodes.Dup && exit.OpCode==OpCodes.Call &&
              exit.Operand is MethodReference quit && quit.FullName=="System.Void System.Environment::Exit(System.Int32)" &&
              exit.Next==ops[^1] && exit.Next.OpCode==OpCodes.Ret &&
              !ops.Any(i=>i.Operand is Instruction t && (t==copy || t==exit) ||
                          i.Operand is Instruction[] ts && ts.Any(s=>s==copy || s==exit)),
              "Unexpected process exit after engine shutdown");
        var il=main.Body.GetILProcessor();
        il.Remove(copy);
        il.Remove(exit);
    }

    static void DisposePlayedColony(ModuleDefinition a,ModuleDefinition platform)
    {
        var shutdown=Method(a,"RimWorldWaylith.Bootstrap","OnAppShuttingDown","System.Void");
        var close=Method(platform,"Nx.Game.GameInput","CloseColony","System.Void");
        var body=shutdown.Body;
        var code=body.Instructions;
        var ret=code[^1];
        var handler=body.ExceptionHandlers.Single();
        Check(shutdown.IsStatic && close.IsStatic && code.Count==15 && ret.Offset==38 &&
              ret.OpCode==OpCodes.Ret && handler.HandlerType==ExceptionHandlerType.Catch &&
              handler.TryStart==code[0] && handler.HandlerEnd==ret &&
              code.Count(i=>i.OpCode==OpCodes.Leave_S && i.Operand==ret)==2 &&
              code[0].Operand is MethodReference service &&
              service.FullName=="System.Void Verse.Steam.SteamManager::ShutdownSteam()",
              "Unexpected shutdown callback");
        // Both existing leave targets and the exclusive catch boundary must
        // point at the new call. Keep the original callback and exception path.
        ret.OpCode=OpCodes.Call;
        ret.Operand=a.ImportReference(close);
        body.GetILProcessor().Emit(OpCodes.Ret);
    }

    static void GuardEntry(ModuleDefinition a,string output)
    {
        // Let an ordinary managed startup exception return to the embedding host so
        // it can flush the device logs. No retry, synthesized success or native fault handler.
        using var platform=ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(output),"Nx.Game.dll"));
        var report=Method(platform,"Nx.Game.PlatformServices","ReportFailure","System.Int32",1);
        var original=a.EntryPoint;
        Check(original.IsStatic && original.ReturnType.FullName=="System.Int32" &&
              original.Parameters.Single().ParameterType.FullName=="System.String[]" &&
              report.Parameters.Single().ParameterType.FullName=="System.Exception","Entry boundary ABI");
        ReturnToHost(original);
        DisposePlayedColony(a,platform);
        var guarded=new MethodDefinition("NxEntry",MethodAttributes.Static|MethodAttributes.Private,a.TypeSystem.Int32);
        original.DeclaringType.Methods.Add(guarded);
        guarded.Parameters.Add(new ParameterDefinition(original.Parameters[0].ParameterType));
        var code=guarded.Body;
        code.Variables.Add(new VariableDefinition(a.TypeSystem.Int32));
        code.InitLocals=true;
        var il=code.GetILProcessor();
        var check=Method(platform,"Nx.Game.PlatformServices","CheckPageSize","System.Void");
        Check(check.IsStatic,"Page size entry check");
        var start=il.Create(OpCodes.Call,a.ImportReference(check));
        var error=il.Create(OpCodes.Call,a.ImportReference(report));
        var end=il.Create(OpCodes.Ldloc_0);
        il.Append(start);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call,original);
        il.Emit(OpCodes.Stloc_0);
        il.Emit(OpCodes.Leave,end);
        il.Append(error);
        il.Emit(OpCodes.Stloc_0);
        il.Emit(OpCodes.Leave,end);
        il.Append(end);
        il.Emit(OpCodes.Ret);
        code.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Catch) {
            CatchType=a.ImportReference(report.Parameters[0].ParameterType),
            TryStart=start,TryEnd=error,HandlerStart=error,HandlerEnd=end
        });
        a.EntryPoint=guarded;
    }

    static void PlatformServices(ModuleDefinition a,string output)
    {
        // The shipping desktop-only loader requests application exit when the client DLL
        // does not exist. Do not initialize a desktop service on a target without that SDK.
        // Leave the initialized flag and API responses untouched.
        var init=Method(a,"Verse.Steam.SteamManager","InitIfNeeded","System.Void");
        var code=init.Body.Instructions;
        Check(init.IsStatic && code.Count==49 && init.Body.ExceptionHandlers.Count==1 &&
              init.Body.ExceptionHandlers[0].CatchType.FullName=="System.DllNotFoundException" &&
              code[0].Operand is FieldReference flag && flag.Name=="initializedInt" &&
              code[2].OpCode==OpCodes.Ret,"Desktop service entry");
        using var platform=ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(output),"Nx.Game.dll"));
        var available=Method(platform,"Nx.Game.PlatformServices","HasDesktopClient","System.Boolean");
        var il=init.Body.GetILProcessor();
        var first=code[0];
        il.InsertBefore(first,il.Create(OpCodes.Call,a.ImportReference(available)));
        il.InsertBefore(first,il.Create(OpCodes.Brtrue_S,first));
        il.InsertBefore(first,il.Create(OpCodes.Ret));
    }

    const string SteamFallback="Waylith.Diagnostics.NoVulkanFallback RimWorldWaylith.SteamLegacyBranch::get_Fallback()";
    const string SteamOverlay="System.Void RimWorldWaylith.SteamOverlayInput::Start(Waylith.EngineApplication)";

    static void OmitDesktopSteamHooks(ModuleDefinition a)
    {
        // The optional Vulkan fallback registers both a Steam beta probe and
        // an installer. Waylith accepts null when the platform has neither.
        var fallback=a.EntryPoint.Body.Instructions.Single(i=>i.Offset==524);
        Check(fallback.OpCode==OpCodes.Call && fallback.Operand is MethodReference get &&
              get.FullName==SteamFallback && fallback.Next.OpCode==OpCodes.Callvirt &&
              fallback.Next.Operand is MethodReference set && set.Name=="set_NoVulkanFallback" &&
              set.Parameters.Single().ParameterType.FullName==get.ReturnType.FullName,
              "Unexpected desktop Vulkan fallback");
        fallback.OpCode=OpCodes.Ldnull;
        fallback.Operand=null;

        // Consume the same application argument without starting the X11 overlay.
        var boot=Method(a,"RimWorldWaylith.Bootstrap","Initialize","System.Void",1);
        var overlay=boot.Body.Instructions.Single(i=>i.Offset==499);
        Check(overlay.OpCode==OpCodes.Call && overlay.Operand is MethodReference start &&
              start.FullName==SteamOverlay && !start.HasThis && overlay.Previous.OpCode==OpCodes.Ldfld &&
              overlay.Previous.Operand is FieldReference app && app.FieldType.FullName=="Waylith.EngineApplication",
              "Unexpected Steam overlay registration");
        overlay.OpCode=OpCodes.Pop;
        overlay.Operand=null;
    }

    static void AuditDesktopSteamHooks(ModuleDefinition a)
    {
        var main=Method(a,"RimWorldWaylith.Program","Main","System.Int32",1);
        var boot=Method(a,"RimWorldWaylith.Bootstrap","Initialize","System.Void",1);
        var value=main.Body.Instructions.Single(i=>i.Operand is MethodReference m && m.Name=="set_NoVulkanFallback").Previous;
        Check(value.OpCode==OpCodes.Ldnull,"Desktop fallback selection");
        Check(!boot.Body.Instructions.Any(i=>i.Operand is MethodReference m && m.FullName==SteamOverlay),
              "Desktop overlay selection");
    }

    const string SteamNoticeSite="System.Void Verse.UIRoot_Entry::Init()";
    const string SteamNoticeHook="System.Boolean Nx.Game.PlatformServices::SuppressSteamNotice()";

    static bool IsSteamNoticeCheck(Instruction check) =>
        check.Offset==32 && check.OpCode==OpCodes.Call && check.Operand is MethodReference original &&
        original.FullName=="System.Boolean Verse.Steam.SteamManager::get_Initialized()" &&
        check.Next.OpCode==OpCodes.Brtrue_S && check.Next.Operand is Instruction end &&
        end.OpCode==OpCodes.Ret && end.Offset==143 && end.Next==null &&
        check.Next.Next.OpCode==OpCodes.Ldstr && check.Next.Next.Operand as string=="SteamClientMissing";

    static void PlatformSteamNotice(ModuleDefinition a,string output)
    {
        // UIRoot_Entry creates the stock SteamClientMissing message after the
        // menu has been initialized. Replace only this presentation predicate.
        // SteamManager.Initialized itself remains false on Horizon.
        using var platform=ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(output),"Nx.Game.dll"));
        var suppress=Method(platform,"Nx.Game.PlatformServices","SuppressSteamNotice","System.Boolean");
        var init=Method(a,"Verse.UIRoot_Entry","Init","System.Void");
        var code=init.Body.Instructions;
        var check=code.Single(i=>i.Offset==32);
        Check(!init.IsStatic && code.Count==41 && !init.Body.HasExceptionHandlers &&
              IsSteamNoticeCheck(check) && suppress.IsPublic && suppress.IsStatic &&
              suppress.FullName==SteamNoticeHook,"Steam notice ABI");
        check.Operand=a.ImportReference(suppress);
    }

    static void PlatformRoot(ModuleDefinition a)
    {
        var setup=Method(a,"RimWorldWaylith.Bootstrap","ConfigureRuntime","System.Void",2);
        var path=setup.Body.Instructions.Single(i=>i.Operand is MethodReference m &&
            m.FullName=="System.String System.Environment::get_ProcessPath()");
        Check(path.Offset==145 && path.Next.Operand is MethodReference dir &&
              dir.FullName=="System.String System.IO.Path::GetDirectoryName(System.String)","Content directory ABI");
        path.Operand=Ref(a,"System.String System.AppContext::get_BaseDirectory()");
        path.Next.OpCode=OpCodes.Nop;
        path.Next.Operand=null;
    }

    static void PlatformWindow(ModuleDefinition a)
    {
        // Select the real-time event manager with virtual monitors. Only its OS surface
        // changes. The engine's explicit headless option remains separate and unchanged.
        var opts=Method(a,"Waylith.EngineApplication","CreatePlatformOptions","Waylith.Windowing.PlatformOptions");
        var code=opts.Body.Instructions;
        Check(code.Count==57 && code[4].Operand is MethodReference h && h.Name=="get_Headless" &&
              code[6].Offset==19 && code[6].OpCode==OpCodes.Ldc_I4_0 && code[8].OpCode==OpCodes.Ldc_I4_5 &&
              code[9].Operand is MethodReference b && b.Name=="set_Backend","Window backend ABI");
        code[6].OpCode=OpCodes.Ldc_I4_6;
        foreach (var item in new[]{(101,1920,1280),(127,1080,720)}) {
            var dimension=code.Single(i=>i.Offset==item.Item1);
            Check(dimension.OpCode==OpCodes.Ldc_I4 && (int)dimension.Operand==item.Item2,"Monitor size");
            dimension.Operand=item.Item3;
        }
        code.Single(i=>i.Offset==96 && (string)i.Operand=="Headless").Operand="Switch";
    }

    static void SurfaceBridge(ModuleDefinition a,string output)
    {
        const string window="Waylith.Windowing.";
        const string off=window+"Backends.Offscreen.OffscreenPlatform";
        var backend=Method(a,off,"get_Backend",window+"Backend").Body.Instructions;
        var extensions=Method(a,off,".cctor","System.Void").Body.Instructions;
        Check(backend.Count==2 && backend[0].OpCode==OpCodes.Ldc_I4_6 && extensions.Count==13 &&
              extensions[4].Operand as string=="VK_KHR_surface" &&
              extensions[8].Operand as string=="VK_EXT_headless_surface","Offscreen window ABI");
        extensions[8].Operand="VK_NN_vi_surface";
        using var platform=ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(output),"Nx.Game.dll"));
        var entry=Method(platform,"Nx.Game.GameSurface","Create","System.UInt64",3);
        var create=Method(a,window+"Vulkan.VulkanSurface","Create","System.UInt64",3);
        Check(create.Body.Instructions.Count==251 && create.IsStatic && entry.IsStatic &&
              create.Parameters[0].ParameterType.FullName==window+"SurfaceHandle" &&
              create.Parameters[1].Name=="vkInstance" && create.Parameters[2].Name=="vkGetInstanceProcAddr" &&
              create.Parameters.Select(p=>p.ParameterType.FullName).SequenceEqual(
                  entry.Parameters.Select(p=>p.ParameterType.FullName)),"Surface creation ABI");
        var il=NewBody(create);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Call,a.ImportReference(entry));
        il.Emit(OpCodes.Ret);
    }

    static void StaticVulkan(ModuleDefinition a,string output)
    {
        // The global commands remain normal imports, resolved by the embedding host.
        // Instance and device command tables still come from BRUTAL's original loader.
        const string type="Brutal.VulkanApi.Vulkan";
        var init=Method(a,type,".cctor","System.Void");
        var code=init.Body.Instructions;
        var first=code.Single(i=>i.Offset==15);
        var lookup=code.Single(i=>i.Offset==217);
        Check(code.Count==60 && first.Operand is MethodReference check && check.Name=="IsWindows" &&
              lookup.Operand is MethodReference export && export.Name=="GetExport" &&
              lookup.Previous.Operand as string=="vkGetInstanceProcAddr" &&
              lookup.Next.Operand is MethodReference ctor && ctor.DeclaringType.Name=="VkGetInstanceProcAddr" &&
              !init.Body.HasExceptionHandlers,"Vulkan loader ABI");
        using var platform=ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(output),"Nx.Game.dll"));
        var bridge=platform.GetType("Nx.Game.GameSurface").Methods.Single(m=>m.Name=="nxVulkanLookup" &&
            m.IsStatic && m.IsPInvokeImpl && m.ReturnType.FullName=="System.IntPtr" && !m.HasParameters);
        var il=init.Body.GetILProcessor();
        while (first!=lookup) {
            var next=first.Next;
            il.Remove(first);
            first=next;
        }
        lookup.Operand=a.ImportReference(bridge);
    }
}

using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class GamePatch
{
    const string ButtonSite="System.Boolean Verse.Widgets::ButtonInvisible(UnityEngine.Rect,System.Boolean)";
    const string ScrollSite="System.Void Verse.Widgets::BeginScrollView(UnityEngine.Rect,UnityEngine.Vector2&,UnityEngine.Rect,System.Boolean)";
    const string ScrollHandler="System.Void Nx.Game.GameInput::ObserveList(UnityEngine.Rect,UnityEngine.Vector2&,UnityEngine.Rect)";
    const string LayoutSite="System.Void Verse.Window::SetInitialSizeAndPosition()";
    const string LayoutHandler="System.Void Nx.Game.GameInput::FitDialog(System.Object)";
    const string TickSite="System.Void Verse.TickManager::TickManagerUpdate()";
    const string ClockOwner="Nx.Game.GamePresentation";
    const string CommandLabel="System.String Nx.Game.GameInput::CommandKey(UnityEngine.KeyCode)";
    const string DesignatorLabel="System.String Nx.Game.GameInput::DesignatorKey(System.Object)";
    const string KeyName="System.String Verse.GenText::ToStringReadable(UnityEngine.KeyCode)";
    const string BindingName="System.String Verse.KeyBindingDef::get_MainKeyLabel()";
    const string DrawLabel="System.Void Verse.Widgets::Label(UnityEngine.Rect,System.String)";

    // Replace only the label producer. Each replacement consumes the same
    // stack argument and has the same instruction length as the original.
    static readonly (string type,string method,int args,string result,int count,int offset,string field)[] LabelSites={
        ("Verse.Command","GizmoOnGUIInt",2,"Verse.GizmoResult",387,447,null),
        ("Verse.DesignatorUtility/<>c__DisplayClass9_0","<GUIDoRotationControls>b__0",0,"System.Void",86,116,"Designator_RotateLeft"),
        ("Verse.DesignatorUtility/<>c__DisplayClass9_0","<GUIDoRotationControls>b__0",0,"System.Void",86,222,"Designator_RotateRight"),
        ("Verse.Designator/<>c__DisplayClass62_0","<DoExtraGuiControls>b__0",0,"System.Void",166,443,"Designator_PreviousDrawStyle"),
        ("Verse.Designator/<>c__DisplayClass62_0","<DoExtraGuiControls>b__0",0,"System.Void",166,514,"Designator_NextDrawStyle")
    };

    static bool LabelSource(MethodDefinition method,Instruction ins,int index)
    {
        var site=LabelSites[index];
        bool command=site.field==null;
        return ins.Offset==site.offset && method.Name==site.method && method.DeclaringType.FullName==site.type &&
            method.Body.Instructions.Count==site.count && method.Parameters.Count==site.args &&
            method.ReturnType.FullName==site.result && ins.OpCode==(command ? OpCodes.Call : OpCodes.Callvirt) &&
            ins.Operand is MethodReference api && api.FullName==(command ? KeyName : BindingName) &&
            ins.Next.OpCode==OpCodes.Call && ins.Next.Operand is MethodReference draw && draw.FullName==DrawLabel &&
            (command || (ins.Previous.OpCode==OpCodes.Ldsfld && ins.Previous.Operand is FieldReference def &&
             def.DeclaringType.FullName=="RimWorld.KeyBindingDefOf" && def.Name==site.field));
    }

    static void ButtonLabels(ModuleDefinition a,ModuleDefinition platform)
    {
        for (int i=0;i<LabelSites.Length;i++) {
            var site=LabelSites[i];
            var source=Method(a,site.type,site.method,site.result,site.args);
            var ins=source.Body.Instructions.Single(x=>x.Offset==site.offset);
            var label=Method(platform,"Nx.Game.GameInput",site.field==null ? "CommandKey" : "DesignatorKey","System.String",1);
            Check(LabelSource(source,ins,i) && label.IsPublic && label.IsStatic &&
                  label.FullName==(site.field==null ? CommandLabel : DesignatorLabel),"Controller label ABI");
            ins.OpCode=OpCodes.Call;
            ins.Operand=a.ImportReference(label);
        }
    }

    static bool IsPlatformCall(Instruction ins,string name)
    {
        return ins.OpCode==OpCodes.Call && ins.Operand is MethodReference call && !call.HasThis &&
               call.DeclaringType.Scope.Name=="Nx.Game" && call.FullName==name;
    }

    static void GameplayHooks(ModuleDefinition a,string output)
    {
        using var platform=ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(output),"Nx.Game.dll"));
        ButtonLabels(a,platform);
        var observe=Method(platform,"Nx.Game.GameInput","ObserveButton","System.Void",1);
        var button=Method(a,"Verse.Widgets","ButtonInvisible","System.Boolean",2);
        var ops=button.Body.Instructions;
        Check(button.IsStatic && button.FullName==ButtonSite && !button.Body.HasExceptionHandlers &&
              ops.Count==9 && ops[7].Operand is MethodReference api && api.Name=="Button" &&
              api.DeclaringType.FullName=="UnityEngine.GUI" && observe.IsPublic && observe.IsStatic &&
              observe.Parameters[0].ParameterType.FullName==button.Parameters[0].ParameterType.FullName,
              "Widget navigation ABI");
        var il=button.Body.GetILProcessor();
        var first=ops[0];
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first,il.Create(OpCodes.Call,a.ImportReference(observe)));

        var list=Method(a,"Verse.Widgets","BeginScrollView","System.Void",4);
        var inspect=Method(platform,"Nx.Game.GameInput","ObserveList","System.Void",3);
        first=list.Body.Instructions[0];
        Check(list.IsStatic && list.FullName==ScrollSite && list.Body.Instructions.Count==46 &&
              !list.Body.HasExceptionHandlers && first.OpCode==OpCodes.Ldsfld &&
              first.Operand is FieldReference depth && depth.Name=="mouseOverScrollViewStack" &&
              inspect.IsStatic && inspect.IsPublic && inspect.FullName==ScrollHandler,"Scroll view ABI");
        il=list.Body.GetILProcessor();
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_1));
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_2));
        il.InsertBefore(first,il.Create(OpCodes.Call,a.ImportReference(inspect)));

        var layout=Method(a,"Verse.Window","SetInitialSizeAndPosition","System.Void");
        var fit=Method(platform,"Nx.Game.GameInput","FitDialog","System.Void",1);
        var last=layout.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ret);
        Check(layout.FullName==LayoutSite && !layout.IsStatic && !layout.Body.HasExceptionHandlers &&
              layout.Body.Instructions.Count==30 && last.Next==null && last.Offset==85 &&
              last.Previous.OpCode==OpCodes.Stfld && last.Previous.Operand is FieldReference rect &&
              rect.Name=="windowRect" && rect.FieldType.FullName=="UnityEngine.Rect" &&
              fit.IsStatic && fit.IsPublic && fit.FullName==LayoutHandler,"Dialog layout ABI");
        il=layout.Body.GetILProcessor();
        il.InsertBefore(last,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(last,il.Create(OpCodes.Call,a.ImportReference(fit)));

        // Keep every original branch, including early exits, pointed at the
        // same instruction. The single return becomes the stop observation.
        var tick=Method(a,"Verse.TickManager","TickManagerUpdate","System.Void");
        var begin=Method(platform,ClockOwner,"BeginTicks","System.Void");
        var end=Method(platform,ClockOwner,"EndTicks","System.Void");
        var ret=tick.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ret);
        Check(tick.FullName==TickSite && !tick.IsStatic && !tick.Body.HasExceptionHandlers &&
              tick.Body.Instructions.Count==109 && ret.Offset==310 && ret.Next==null &&
              begin.IsPublic && begin.IsStatic && end.IsPublic && end.IsStatic,"Tick timer ABI");
        il=tick.Body.GetILProcessor();
        il.InsertBefore(tick.Body.Instructions[0],il.Create(OpCodes.Call,a.ImportReference(begin)));
        ret.OpCode=OpCodes.Call;
        ret.Operand=a.ImportReference(end);
        il.Append(il.Create(OpCodes.Ret));
    }

    static void FrameCosts(ModuleDefinition a,string output)
    {
        using var platform=ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(output),"Nx.Game.dll"));
        var frame=Method(a,"Waylith.EngineApplication","RunFrame","System.Void");
        var code=frame.Body.Instructions;
        Check(code.Count==691 && frame.Body.ExceptionHandlers.Count==14,"Engine timing ABI");
        var il=frame.Body.GetILProcessor();
        foreach (var (label,offset,type,method,timer) in new[]{
            ("GameUpdate",1512,"System.Action","Invoke","Update"),
            ("WaitForRenderThreadDequeue",1665,"Waylith.Rendering.RenderThread","WaitForFrameDequeued","Dequeue"),
            ("CaptureFrame",1756,"Waylith.Rendering.FrameRenderer","CaptureFrame","Capture")}) {
            var scope=code.Single(i=>i.OpCode==OpCodes.Ldstr && (string)i.Operand==label);
            var call=code.Single(i=>i.Offset==offset && i.OpCode==OpCodes.Callvirt);
            var begin=Method(platform,ClockOwner,"Begin"+timer,"System.Void");
            var end=Method(platform,ClockOwner,"End"+timer,"System.Void");
            Check(scope.Offset<offset && offset-scope.Offset<48 &&
                  scope.Next.Operand is MethodReference s && s.Name=="Scope" &&
                  call.Operand is MethodReference body && body.DeclaringType.FullName==type && body.Name==method &&
                  begin.IsPublic && begin.IsStatic && end.IsPublic && end.IsStatic,"Frame timing "+label);
            // Branches targeting the existing label must run the same marker.
            il.InsertAfter(scope,il.Create(OpCodes.Call,a.ImportReference(begin)));
            il.InsertAfter(call,il.Create(OpCodes.Call,a.ImportReference(end)));
        }
        // Reject a new displacement that no longer fits a short branch.
        int position=0;
        foreach (var op in code) { op.Offset=position; position+=op.GetSize(); }
        foreach (var op in code.Where(i=>i.OpCode.OperandType==OperandType.ShortInlineBrTarget)) {
            int distance=((Instruction)op.Operand).Offset-op.Next.Offset;
            Check(distance>=sbyte.MinValue && distance<=sbyte.MaxValue,"Short branch in timed engine frame");
        }
    }
}

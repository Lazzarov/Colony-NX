using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class GamePatch
{
    public static int AuditGameCode(string original,string target)
    {
        using var a=ModuleDefinition.ReadModule(original);
        using var b=ModuleDefinition.ReadModule(target);
        var before=a.GetTypes().ToArray();
        var after=b.GetTypes().ToArray();
        Check(before.Length==after.Length && a.Assembly.Name.FullName==b.Assembly.Name.FullName,"Type set");
        int checkedBodies=0,services=0,steamNotice=0,saveCalls=0,xmlLocals=0,xmlCalls=0,buttons=0,timers=0,lists=0,layouts=0;
        int labels=0,workshopMenus=0,layoutMask=0;
        for (int i=0;i<before.Length;i++) {
            var x=before[i];
            var y=after[i];
            Check(x.FullName==y.FullName && x.Attributes==y.Attributes && x.Methods.Count==y.Methods.Count &&
                  x.Fields.Count==y.Fields.Count && x.BaseType?.FullName==y.BaseType?.FullName,"Type identity");
            for (int j=0;j<x.Fields.Count;j++) {
                var old=x.Fields[j];
                var current=y.Fields[j];
                Check(old.FullName==current.FullName && old.Attributes==current.Attributes &&
                      Equals(old.Constant,current.Constant) && old.InitialValue.SequenceEqual(current.InitialValue),
                      "Field changed");
            }
            for (int j=0;j<x.Methods.Count;j++) {
                var m=x.Methods[j];
                var n=y.Methods[j];
                Check(m.FullName==n.FullName && m.Attributes==n.Attributes && m.ImplAttributes==n.ImplAttributes &&
                      m.HasBody==n.HasBody,"Method identity");
                if (!m.HasBody) continue;
                var first=m.Body;
                var second=n.Body;
                int prefix=0,delta=0,suffix=0;
                if (m.FullName==ButtonSite) {
                    var code=second.Instructions;
                    Check(code[0].OpCode==OpCodes.Ldarg_0 && IsPlatformCall(code[1],
                        "System.Void Nx.Game.GameInput::ObserveButton(UnityEngine.Rect)"),"Button observation");
                    prefix=2;
                    delta=code[prefix].Offset;
                    buttons++;
                }
                if (m.FullName==ScrollSite) {
                    var code=second.Instructions;
                    Check(code[0].OpCode==OpCodes.Ldarg_0 && code[1].OpCode==OpCodes.Ldarg_1 &&
                          code[2].OpCode==OpCodes.Ldarg_2 && IsPlatformCall(code[3],ScrollHandler),"List input");
                    prefix=4;
                    delta=code[prefix].Offset;
                    lists++;
                }
                if (m.FullName==LayoutSite) {
                    var code=second.Instructions;
                    Check(code[^3].OpCode==OpCodes.Ldarg_0 && IsPlatformCall(code[^2],LayoutHandler) &&
                          code[^1].OpCode==OpCodes.Ret && first.Instructions[^1].OpCode==OpCodes.Ret,
                          "Dialog sizing");
                    suffix=2;
                    layouts++;
                }
                if (m.FullName==TickSite) {
                    var code=second.Instructions;
                    Check(IsPlatformCall(code[0],"System.Void Nx.Game.GamePresentation::BeginTicks()") &&
                          IsPlatformCall(code[^2],"System.Void Nx.Game.GamePresentation::EndTicks()") &&
                          code[^1].OpCode==OpCodes.Ret && first.Instructions[^1].OpCode==OpCodes.Ret,
                          "Tick time boundaries");
                    prefix=suffix=1;
                    delta=code[1].Offset;
                    timers++;
                }
                if (m.DeclaringType.FullName=="Verse.Steam.SteamManager" && m.Name=="InitIfNeeded") {
                    services++;
                    var code=second.Instructions;
                    Check(IsPlatformCall(code[0],"System.Boolean Nx.Game.PlatformServices::HasDesktopClient()") &&
                          code[1].OpCode==OpCodes.Brtrue_S && code[1].Operand==code[3] && code[2].OpCode==OpCodes.Ret,
                          "Platform selection");
                    prefix=3;
                    delta=code[3].Offset;
                }
                int removed=0;
                if (m.FullName==ScenarioMenu || m.FullName==ModMenu) {
                    removed=AuditWorkshopMenu(m,n);
                    workshopMenus++;
                }
                Check(first.Instructions.Count+prefix+suffix-removed==second.Instructions.Count &&
                      first.InitLocals==second.InitLocals && first.Variables.Count==second.Variables.Count &&
                      first.ExceptionHandlers.Count==second.ExceptionHandlers.Count,"Body dimensions");
                bool xml=IsXmlReader(m);
                for (int k=0;k<first.Variables.Count;k++) {
                    if (xml && k==0) {
                        Check(first.Variables[k].VariableType.FullName==MappedXml &&
                              second.Variables[k].VariableType.FullName=="System.IO.FileStream","XML file handle");
                        xmlLocals++;
                        continue;
                    }
                    Check(first.Variables[k].VariableType.FullName==second.Variables[k].VariableType.FullName,"Local type");
                }
                for (int k=0;removed==0 && k<first.Instructions.Count;k++) {
                    var r=first.Instructions[k];
                    var s=second.Instructions[k+prefix];
                    if ((m.Name=="MainMenuOnGUI" || m.Name=="LearningReadoutOnGUI" ||
                         (m.Name=="Update" && m.DeclaringType.FullName=="RimWorld.ResolutionUtility")) &&
                        AuditLayout(m,r,s,ref layoutMask)) continue;
                    if (suffix!=0 && k==first.Instructions.Count-1) {
                        Check(s.Offset==r.Offset+delta && s==second.Instructions[^(suffix+1)] &&
                              r.OpCode==OpCodes.Ret,"Adapted return");
                        continue;
                    }
                    if (xml && XmlCall(r,s)) {
                        xmlCalls++;
                        continue;
                    }
                    if (r.Offset==32 && m.FullName==SteamNoticeSite) {
                        Check(IsSteamNoticeCheck(r) && s.Offset==r.Offset && IsPlatformCall(s,SteamNoticeHook),
                              "Steam notice selection");
                        steamNotice++;
                        continue;
                    }
                    if (s.Operand is MethodReference label && (label.FullName==CommandLabel || label.FullName==DesignatorLabel)) {
                        int site=-1;
                        for (int q=0;q<LabelSites.Length;q++)
                            if (LabelSites[q].offset==r.Offset && LabelSites[q].method==m.Name &&
                                LabelSites[q].type==m.DeclaringType.FullName) { site=q; break; }
                        Check(site>=0 && (labels&(1<<site))==0 && s.Offset==r.Offset && LabelSource(m,r,site) &&
                              IsPlatformCall(s,LabelSites[site].field==null ? CommandLabel : DesignatorLabel),
                              "Unexpected controller label");
                        labels|=1<<site;
                        continue;
                    }
                    if (s.Operand is MethodReference call && call.DeclaringType.FullName==Adapter) {
                        Check(SaveCall(m,r,s),"Unrecognized save platform call in "+m.FullName);
                        saveCalls++;
                        continue;
                    }
                    if (s.Offset!=r.Offset+delta || r.OpCode!=s.OpCode || !SameOperand(r.Operand,s.Operand,delta))
                        throw new InvalidDataException("Instruction changed in "+m.FullName+" at "+r.Offset);
                }
                for (int k=0;k<first.ExceptionHandlers.Count;k++) {
                    var old=first.ExceptionHandlers[k];
                    var current=second.ExceptionHandlers[k];
                    Check(old.HandlerType==current.HandlerType && old.CatchType?.FullName==current.CatchType?.FullName &&
                          SameOperand(old.TryStart,current.TryStart,delta) && SameOperand(old.TryEnd,current.TryEnd,delta) &&
                          SameOperand(old.HandlerStart,current.HandlerStart,delta) && SameOperand(old.HandlerEnd,current.HandlerEnd,delta) &&
                          SameOperand(old.FilterStart,current.FilterStart,delta),"Exception region changed");
                }
                checkedBodies++;
            }
        }
        Check(labels==(1<<LabelSites.Length)-1 && services==1 && steamNotice==1 && workshopMenus==2 &&
              buttons==1 && lists==1 && layouts==1 && timers==1 && saveCalls==SaveSites.Length && xmlLocals==1 && xmlCalls==3 &&
              checkedBodies>1000,"Missing platform calls");
        Check(layoutMask==255,"Missing 720p layout hooks");
        return checkedBodies;
    }

    static bool SameOperand(object a,object b,int delta)
    {
        if (a==null || b==null) return a==b;
        if (a is Instruction jump && b is Instruction target) return jump.Offset+delta==target.Offset;
        if (a is Instruction[] list && b is Instruction[] other) {
            if (list.Length!=other.Length) return false;
            for (int i=0;i<list.Length;i++) if (list[i].Offset+delta!=other[i].Offset) return false;
            return true;
        }
        if (a is MemberReference m && b is MemberReference n) return m.FullName==n.FullName;
        if (a is VariableDefinition x && b is VariableDefinition y) return x.Index==y.Index;
        if (a is ParameterDefinition p && b is ParameterDefinition q) return p.Index==q.Index;
        if (a is CallSite first && b is CallSite second) return first.FullName==second.FullName;
        return Equals(a,b);
    }
}

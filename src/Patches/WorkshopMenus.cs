using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class GamePatch
{
    const string ScenarioMenu="System.Void RimWorld.Page_SelectScenario::DoScenarioSelectionList(UnityEngine.Rect)";
    const string ModMenu="System.Void RimWorld.Page_ModsConfig::DoBottomButtons(UnityEngine.Rect)";

    // Both menu actions call SteamUtils.GetAppID before checking for a client.
    // Keep local scenarios, the forum option and saving/loading mod lists.
    static void OmitWorkshopMenus(ModuleDefinition module)
    {
        var scenarios=Method(module,"RimWorld.Page_SelectScenario","DoScenarioSelectionList","System.Void",1);
        var mods=Method(module,"RimWorld.Page_ModsConfig","DoBottomButtons","System.Void",1);
        var s=scenarios.Body.Instructions;
        var b=mods.Body.Instructions;
        Check(scenarios.FullName==ScenarioMenu && !scenarios.Body.HasExceptionHandlers && s.Count==99 &&
              s[54].Operand as string=="ScenariosCustom" && s[62].OpCode==OpCodes.Ldc_I4_2 &&
              s[65].OpCode==OpCodes.Ldloc_2 && s[71].Operand as string=="ScenariosSteamWorkshop" &&
              s[78].Operand as string=="OpenSteamWorkshop" && s[85].Operand is MethodReference open &&
              open.FullName=="System.Void Verse.SteamUtility::OpenSteamWorkshopPage()" &&
              s[88].OpCode==OpCodes.Ldc_I4_3 && s[91].OpCode==OpCodes.Ldloc_2 &&
              s[92].Operand is MethodReference end && end.FullName=="System.Void Verse.Listing::End()",
              "Unexpected scenario Workshop section");
        Check(mods.FullName==ModMenu && !mods.Body.HasExceptionHandlers && b.Count==215 &&
              b[31].OpCode==OpCodes.Brfalse && b[31].Operand==b[87] &&
              b[36].OpCode==OpCodes.Dup && b[37].Operand as string=="FromWorkshop" &&
              b[58].Operand is MethodReference add && add.Name=="Add" && b[59].OpCode==OpCodes.Dup &&
              b[60].Operand as string=="FromForum" && b[87].OpCode==OpCodes.Dup &&
              b[88].Operand as string=="UnsubscribeMultiple" && b[98].Operand==b[159] &&
              b[159].Operand as string=="SaveLoadList","Unexpected mod Workshop controls");

        // The unclicked Get Mods branch still has the WidgetRow on the stack.
        // Continue directly at its next local button, just like fall-through.
        b[31].Operand=b[159];
        for (int i=158;i>=87;i--) b.RemoveAt(i);
        for (int i=58;i>=36;i--) b.RemoveAt(i);
        for (int i=90;i>=65;i--) s.RemoveAt(i);
    }

    // Independently select the surviving original IL by byte range. Check
    // every remaining operand, including branches across the removed UI.
    static int AuditWorkshopMenu(MethodDefinition original,MethodDefinition output)
    {
        bool scenarios=original.FullName==ScenarioMenu;
        var before=original.Body.Instructions;
        var after=output.Body.Instructions;
        var kept=before.Where(i=>scenarios ? i.Offset<0xc6 || i.Offset>=0x11d :
            (i.Offset<0x78 || i.Offset>=0xbd) && (i.Offset<0x113 || i.Offset>=0x1f2)).ToArray();
        int removed=scenarios ? 26 : 95;
        Check(!original.Body.HasExceptionHandlers && before.Count-kept.Length==removed &&
              kept.Length==after.Count,"Workshop UI bounds");
        for (int i=0;i<kept.Length;i++) {
            var old=kept[i];
            var current=after[i];
            Check(old.OpCode==current.OpCode,"Workshop UI opcode");
            if (old.Operand is Instruction branch) {
                int offset=branch.Offset;
                if (!scenarios && old.Offset==0x63 && offset==0x113) offset=0x1f2;
                int target=Array.FindIndex(kept,x=>x.Offset==offset);
                Check(target>=0 && current.Operand==after[target],"Workshop UI branch");
            } else {
                Check(old.Operand is not Instruction[] && SameOperand(old.Operand,current.Operand,0),
                      "Workshop UI operand");
            }
        }
        return removed;
    }
}

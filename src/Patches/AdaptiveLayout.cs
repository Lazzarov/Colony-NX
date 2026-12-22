using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class GamePatch
{
    const string MenuDraw="System.Void RimWorld.MainMenuDrawer::MainMenuOnGUI()";
    const string HelperDraw="System.Void RimWorld.LearningReadout::LearningReadoutOnGUI()";
    const string MenuOffset="System.Single Nx.Game.GameInput::MenuPanelOffset()";
    const string HelperVisible="System.Boolean Nx.Game.GameInput::ShowLearningReadout()";
    const string ResolutionUpdate="System.Void RimWorld.ResolutionUtility::Update()";
    const string MinimumWidth="System.Int32 Nx.Game.GameInput::MinimumLayoutWidth()";
    static string LayoutTarget(int bit) => bit switch {
        1=>MenuOffset,2=>MinimumWidth,4=>HelperVisible,
        8=>"System.Single Nx.Game.GameInput::MenuPanelMargin()",
        16=>"System.Single Nx.Game.GameInput::MenuTitleScale()",
        32=>"System.Int32 Nx.Game.GameInput::MenuLogoRight()",
        64=>"System.Single Nx.Game.GameInput::TranslationPanelHeight()",
        128=>"System.Single Nx.Game.GameInput::TranslationPanelTop()",
        _=>throw new InvalidOperationException("Unknown layout hook")
    };

    static int LayoutSource(MethodDefinition method,Instruction op)
    {
        if (method.FullName==MenuDraw && method.Body.Instructions.Count==182) {
            if (op.OpCode==OpCodes.Ldc_R4 && op.Operand is float value) {
                if (op.Offset==65 && value==50f && op.Previous.OpCode==OpCodes.Sub && op.Next.OpCode==OpCodes.Add) return 1;
                if (op.Offset==112 && value==30f && op.Previous.OpCode==OpCodes.Sub && op.Next.OpCode==OpCodes.Sub) return 8;
                if (op.Offset==602 && value==100f && op.Previous.OpCode==OpCodes.Ldc_R4 &&
                    op.Previous.Operand is float left && left==8f && op.Next.OpCode==OpCodes.Ldc_R4 &&
                    op.Next.Operand is float panelWidth && panelWidth==300f) return 128;
                if (op.Offset==612 && value==400f && op.Next.OpCode==OpCodes.Newobj &&
                    op.Next.Operand is MethodReference rect && rect.DeclaringType.FullName=="UnityEngine.Rect") return 64;
                if (op.Offset==388 && value==.5f && op.Next.OpCode==OpCodes.Call &&
                    op.Next.Operand is MethodReference mul && mul.Name=="op_Multiply" &&
                    mul.DeclaringType.FullName=="UnityEngine.Vector2") return 16;
            }
            if (op.Offset==496 && op.OpCode==OpCodes.Ldsfld && op.Operand is FieldReference screen &&
                screen.FullName=="System.Int32 Verse.UI::screenWidth" && op.Next.OpCode==OpCodes.Ldc_I4_8) return 32;
        }
        if (method.FullName==ResolutionUpdate && method.Body.Instructions.Count==95 && op.Offset==161 &&
            op.OpCode==OpCodes.Ldc_I4 && op.Operand is int width && width==1024 &&
            op.Previous.OpCode==OpCodes.Ldsfld && op.Previous.Operand is FieldReference field &&
            field.FullName=="System.Int32 Verse.UI::screenWidth" && op.Next.OpCode==OpCodes.Bge &&
            op.Next.Operand is Instruction target && target.Offset==325) return 2;
        if (method.FullName==HelperDraw && method.Body.Instructions.Count==109 && op.Offset==7 &&
            op.OpCode==OpCodes.Call && op.Operand is MethodReference api &&
            api.FullName=="System.Boolean RimWorld.TutorSystem::get_AdaptiveTrainingEnabled()" &&
            op.Next.OpCode==OpCodes.Brtrue_S) return 4;
        return 0;
    }

    static void AdaptLayout(ModuleDefinition game,ModuleDefinition platform)
    {
        var menu=Method(game,"RimWorld.MainMenuDrawer","MainMenuOnGUI","System.Void");
        var helper=Method(game,"RimWorld.LearningReadout","LearningReadoutOnGUI","System.Void");
        var resolution=Method(game,"RimWorld.ResolutionUtility","Update","System.Void");
        foreach (var (method,offset,bit,hook,result) in new[]{
            (menu,65,1,"MenuPanelOffset","System.Single"),
            (menu,112,8,"MenuPanelMargin","System.Single"),
            (menu,388,16,"MenuTitleScale","System.Single"),
            (menu,496,32,"MenuLogoRight","System.Int32"),
            (menu,602,128,"TranslationPanelTop","System.Single"),
            (menu,612,64,"TranslationPanelHeight","System.Single"),
            (resolution,161,2,"MinimumLayoutWidth","System.Int32"),
            (helper,7,4,"ShowLearningReadout","System.Boolean")}) {
            var op=method.Body.Instructions.Single(i=>i.Offset==offset);
            Check(LayoutSource(method,op)==bit,"Unexpected 720p layout source");
            var target=Method(platform,"Nx.Game.GameInput",hook,result);
            Check(target.IsPublic && target.IsStatic && target.FullName==LayoutTarget(bit),
                  "720p layout ABI");
            op.OpCode=OpCodes.Call;
            op.Operand=game.ImportReference(target);
        }
    }

    static bool AuditLayout(MethodDefinition method,Instruction before,Instruction after,ref int mask)
    {
        int bit=LayoutSource(method,before);
        if (bit==0) return false;
        Check((mask&bit)==0 && before.Offset==after.Offset &&
              IsPlatformCall(after,LayoutTarget(bit)),"720p layout mismatch");
        mask|=bit;
        return true;
    }
}

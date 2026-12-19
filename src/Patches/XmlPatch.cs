using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static partial class GamePatch
{
    const string MappedXml="Verse.MemoryMappedFileSpanWrapper";
    static bool IsXmlReader(MethodDefinition m) =>
        m.DeclaringType.FullName=="Verse.LoadableXmlAsset" && m.IsConstructor && !m.IsStatic &&
        m.Parameters.Count==2 && m.Parameters[0].ParameterType.FullName=="System.IO.FileInfo" &&
        m.Parameters[1].ParameterType.FullName=="Verse.ModContentPack";

    // Same instruction widths and stack depths. The original finally already
    // calls IDisposable.Dispose, so it closes the FileStream on every path.
    static bool XmlCall(Instruction original,Instruction changed)
    {
        if (original.Offset!=changed.Offset || original.Operand is not MethodReference old ||
            old.DeclaringType.FullName!=MappedXml || !old.HasThis ||
            changed.Operand is not MethodReference target) return false;
        return original.Offset switch {
            0x2b => original.OpCode==OpCodes.Newobj && changed.OpCode==OpCodes.Callvirt &&
                old.FullName=="System.Void "+MappedXml+"::.ctor(System.IO.FileInfo)" &&
                target.HasThis && target.FullName=="System.IO.FileStream System.IO.FileInfo::OpenRead()",
            0x35 => original.OpCode==OpCodes.Callvirt && changed.OpCode==OpCodes.Callvirt &&
                old.FullName=="System.Int64 "+MappedXml+"::get_FileSize()" &&
                target.HasThis && target.FullName=="System.Int64 System.IO.Stream::get_Length()",
            0x3a => original.OpCode==OpCodes.Callvirt && changed.OpCode==OpCodes.Call &&
                old.FullName=="System.ReadOnlySpan`1<System.Byte> "+MappedXml+"::GetReadOnlySpan(System.Int64,System.Int64)" &&
                !target.HasThis && target.DeclaringType.Scope.Name=="Nx.Game" &&
                target.FullName=="System.ReadOnlySpan`1<System.Byte> Nx.Game.AssetReads::ReadXml(System.IO.Stream,System.Int64,System.Int64)",
            _ => false
        };
    }

    static void XmlFiles(ModuleDefinition a,string output)
    {
        var m=a.GetType("Verse.LoadableXmlAsset").Methods.Single(IsXmlReader);
        var ops=m.Body.Instructions;
        var local=m.Body.Variables[0];
        Check(ops.Count==111 && local.VariableType.FullName==MappedXml &&
              m.Body.ExceptionHandlers.Any(h=>h.HandlerType==ExceptionHandlerType.Finally &&
                h.TryStart.Offset==0x31 && h.HandlerStart.Offset==0xd1 && h.HandlerEnd.Offset==0xdb) &&
              ops.Single(i=>i.Offset==0xd5).Operand is MethodReference close &&
              close.FullName=="System.Void System.IDisposable::Dispose()" &&
              ops.Single(i=>i.Offset==0x32).OpCode==OpCodes.Ldc_I4_0,"XML read lifetime");
        using var platform=ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(output),"Nx.Game.dll"));
        var open=Ref(a,"System.IO.FileStream System.IO.FileInfo::OpenRead()");
        var size=Ref(a,"System.Int64 System.IO.Stream::get_Length()");
        var read=Method(platform,"Nx.Game.AssetReads","ReadXml","System.ReadOnlySpan`1<System.Byte>",3);
        void Change(int offset,OpCode code,MethodReference method) {
            var old=ops.Single(i=>i.Offset==offset);
            var call=Instruction.Create(code,method);
            call.Offset=offset;
            Check(XmlCall(old,call),"XML source ABI at "+offset);
            old.OpCode=code;
            old.Operand=method;
        }
        Change(0x2b,OpCodes.Callvirt,open);
        Change(0x35,OpCodes.Callvirt,size);
        Change(0x3a,OpCodes.Call,a.ImportReference(read));
        local.VariableType=open.ReturnType;
    }
}

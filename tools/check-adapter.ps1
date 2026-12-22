#Requires -Version 7.5
# Recompile the managed Switch adapter in memory. All references come from
# the pinned ARM64 runtime or the specified Windows installation.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$GameRoot)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$hostFile = Join-Path $root 'runtime/host-b4.zip'
if ((Get-FileHash -LiteralPath $hostFile).Hash -ne '63a3399558b07e3318d4a58a83876adb21409f6d78870f95885d6c825106c338') {
    throw 'Expected the exported Beta 4 runtime'
}
$version = (Get-Content -LiteralPath (Join-Path $GameRoot 'Version.txt') -Raw).Trim()
$catalog = Get-Content -LiteralPath (Join-Path $root 'src/InstallerCore/GameBuilds.json') -Raw | ConvertFrom-Json
$selected = @($catalog | Where-Object Version -CEQ $version)
if ($selected.Count -ne 1) { throw 'Unsupported game build' }
$references = [Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
$archive = [IO.Compression.ZipFile]::OpenRead($hostFile)
try {
    $stream = [IO.StreamReader]::new($archive.GetEntry("$($selected[0].AssemblyVersion)/files.json").Open())
    try { $files = $stream.ReadToEnd() | ConvertFrom-Json } finally { $stream.Dispose() }
    foreach ($item in $archive.Entries) {
        if (!$item.FullName.StartsWith('managed/') -or $item.Name -ceq 'Nx.Game.dll') { continue }
        $inputStream = $item.Open()
        $memory = [IO.MemoryStream]::new()
        try {
            $inputStream.CopyTo($memory)
            $memory.Position = 0
            $references.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromStream($memory))
        } finally { $inputStream.Dispose(); $memory.Dispose() }
    }
} finally { $archive.Dispose() }
if ($references.Count -ne 172) { throw 'Incorrect framework count' }
foreach ($name in 'Waylith.Windowing.dll','Brutal.Vulkan.dll','Brutal.Core.Common.dll','Waylith.dll','Assembly-CSharp.dll','UnityStubs.dll') {
    $record = $files | Where-Object Name -CEQ $name
    $expected = if ($record.Kind -ceq 'patch') { $record.InputHash } else { $record.Hash }
    $data = [IO.File]::ReadAllBytes((Join-Path $GameRoot $name))
    if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($data)) -ne $expected) {
        throw "Unexpected reference $name"
    }
    $memory = [IO.MemoryStream]::new($data, $false)
    try { $references.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromStream($memory)) }
    finally { $memory.Dispose() }
}
$trees = [Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
foreach ($source in Get-Content -LiteralPath (Join-Path $root 'port/managed.list')) {
    if ($source -cnotmatch '^(apps/game|platform/[a-z]+)/[A-Za-z0-9]+\.cs$') { throw 'Source path' }
    $file = Join-Path $root "port/$source"
    $text = [IO.File]::ReadAllText($file).Replace([Environment]::NewLine, [string][char]10)
    $trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($text))
}
$opts = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new(
    [Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary).WithDeterministic($true).WithAllowUnsafe(
    $true).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release)
$compilation = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('Nx.Game',$trees,$references,$opts)
$buffer = [IO.MemoryStream]::new()
try {
    $result = $compilation.Emit($buffer)
    $errors = @($result.Diagnostics | Where-Object { $_.Severity -in 'Warning','Error' })
    if (!$result.Success -or $errors.Count -gt 0) { throw ($errors -join [Environment]::NewLine) }
    $digest = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($buffer.ToArray()))
    "Nx.Game.dll  $digest"
    if ($digest -ne ($files | Where-Object Name -CEQ 'Nx.Game.dll').Hash) {
        throw 'Compiler output differs from Beta 4. Check the source files and the Roslyn version.'
    }
} finally { $buffer.Dispose() }

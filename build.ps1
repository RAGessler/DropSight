# Builds dist\DropSight.dll against your own copy of the game, after running the tests.
# Needs Nuclear Option with BepInEx 5. No .NET SDK required.
param([string]$Game = "${env:ProgramFiles(x86)}\Steam\steamapps\common\Nuclear Option")
$ErrorActionPreference = "Stop"
$managed = "$Game\NuclearOption_Data\Managed"
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
New-Item -ItemType Directory -Force "$PSScriptRoot\dist", "$PSScriptRoot\tests\bin" | Out-Null

# The prediction itself needs nothing from the game but Unity's vector maths.
Copy-Item "$managed\UnityEngine.CoreModule.dll", "$managed\netstandard.dll" "$PSScriptRoot\tests\bin"
& $csc /nologo "/out:$PSScriptRoot\tests\bin\Tests.exe" "/reference:$managed\UnityEngine.CoreModule.dll" "/reference:$managed\netstandard.dll" `
    "$PSScriptRoot\src\Fall.cs" "$PSScriptRoot\src\CompassLayout.cs" "$PSScriptRoot\tests\Tests.cs"
if ($LASTEXITCODE -ne 0) { throw "Test build failed" }
& "$PSScriptRoot\tests\bin\Tests.exe"
if ($LASTEXITCODE -ne 0) { throw "Tests failed" }

# The compiler cannot check what the mod reaches by name, so check it here.
Add-Type -Path "$Game\BepInEx\core\Mono.Cecil.dll"
$module = [Mono.Cecil.ModuleDefinition]::ReadModule("$managed\Assembly-CSharp.dll")
$names = [regex]::Matches(((Get-Content "$PSScriptRoot\src\*.cs" -Raw) -join "`n"), 'Find\(typeof\((\w+)\), "(\w+)"\)')
if ($names.Count -eq 0) { throw "no game fields found to check" }
foreach ($m in $names) {
    $type = $module.Types | Where-Object { $_.Name -eq $m.Groups[1].Value }
    if (-not ($type.Fields | Where-Object { $_.Name -eq $m.Groups[2].Value })) { throw "game field missing: $($m.Value)" }
}
"ok $($names.Count) game fields"
$module.Dispose()

$refs = @('mscorlib', 'netstandard', 'System', 'System.Core', 'UnityEngine', 'UnityEngine.CoreModule', 'UnityEngine.UI', 'UnityEngine.UIModule',
    'UnityEngine.IMGUIModule', 'UnityEngine.InputLegacyModule', 'UnityEngine.TextRenderingModule', 'UnityEngine.PhysicsModule',
    'Unity.RenderPipelines.Core.Runtime', 'Unity.RenderPipelines.Universal.Runtime', 'Unity.TextMeshPro', 'Assembly-CSharp', 'Mirage' |
    ForEach-Object { "$managed\$_.dll" }) + "$Game\BepInEx\core\BepInEx.dll", "$Game\BepInEx\core\0Harmony.dll"
& $csc /nologo /noconfig /nostdlib+ /target:library "/out:$PSScriptRoot\dist\DropSight.dll" `
    ($refs | ForEach-Object { "/reference:$_" }) "$PSScriptRoot\src\*.cs"
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
"built dist\DropSight.dll"

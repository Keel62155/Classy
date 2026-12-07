# Converts the wave's GLSL (shaders\wave\*.vert/.frag, from tools\extract-wave.mjs) to Direct3D 11 bytecode,
# the same way as convert-shader.ps1: #version 300 es -> 310 es, glslang (SPIR-V), SPIRV-Cross (HLSL SM5), fxc.
param([Parameter(Mandatory)][string]$Tools)  # glslang and SPIRV-Cross, as for convert-shader.ps1
$ErrorActionPreference = 'Continue'
$dir = Join-Path (Split-Path $PSScriptRoot -Parent) 'shaders\wave'
$glslang = Join-Path $Tools 'build-glslang\StandAlone\Release\glslang.exe'
$cross = Join-Path $Tools 'build-spirv-cross\Release\spirv-cross.exe'
$fxc = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin\*\x64\fxc.exe' | Sort-Object FullName | Select-Object -Last 1 -ExpandProperty FullName
foreach ($f in Get-ChildItem $dir -Include *.vert, *.frag -Recurse | Where-Object { $_.Name -notmatch '^dot_|.prep.' }) {
    $stage = if ($f.Extension -eq '.vert') { 'vs' } else { 'ps' }
    $base = Join-Path $dir $f.BaseName
    $prep = "$base.prep$($f.Extension)"
    (Get-Content $f.FullName -Raw).Replace('#version 300 es', '#version 310 es') | Set-Content $prep -NoNewline -Encoding ascii
    & $glslang -G --auto-map-locations --auto-map-bindings -o "$base.spv" $prep | Out-Null
    if ($LASTEXITCODE) { & $glslang -G --auto-map-locations --auto-map-bindings -o "$base.spv" $prep; throw "glslang failed: $($f.Name)" }
    & $cross "$base.spv" --hlsl --shader-model 50 --output "$base.hlsl"
    if ($LASTEXITCODE) { throw "SPIRV-Cross failed: $($f.Name)" }
    # GL counts rows from the bottom, D3D's SV_Position from the top (as convert-shader.ps1 does for the glass)
    $anchor = 'gl_FragCoord = stage_input.gl_FragCoord;'
    $h = Get-Content "$base.hlsl" -Raw
    if ($h.Contains($anchor)) { Set-Content "$base.hlsl" ($h.Replace($anchor, $anchor + "`n    gl_FragCoord.y = uPx.y - gl_FragCoord.y; // Classy: GL row origin") ) -NoNewline -Encoding ascii }
    $out = & $fxc /nologo /T "$($stage)_5_0" /E main /O3 /Fo "$base.cso" "$base.hlsl" 2>&1
    if ($LASTEXITCODE) { $out | Write-Host; throw "fxc failed: $($f.Name)" }
    '{0} -> {1} bytes' -f $f.Name, (Get-Item "$base.cso").Length
}

param(
    [Parameter(Mandatory = $true)]
    [string]$GameRoot,
    [switch]$AllInterop
)

$ErrorActionPreference = 'Stop'

Write-Warning 'vendor/ MUST be populated directly from your OpenBeta game installation. Never symlink or junction vendor/ from wicked-unbound (different game build).'

$gameRootResolved = (Resolve-Path -LiteralPath $GameRoot).Path
$loaderRoot = Join-Path $gameRootResolved 'MelonLoader'
$interopRoot = Join-Path $loaderRoot 'Il2CppAssemblies'
$net6Root = Join-Path $loaderRoot 'net6'

if (-not (Test-Path -LiteralPath $interopRoot -PathType Container)) {
    throw "Missing generated interop directory: $interopRoot"
}
if (-not (Test-Path -LiteralPath $net6Root -PathType Container)) {
    throw "Missing MelonLoader net6 directory: $net6Root"
}

$refsTarget = Join-Path $PSScriptRoot 'vendor/refs'
$generatedTarget = Join-Path $PSScriptRoot 'vendor/generated'
$srcRoot = Join-Path $PSScriptRoot 'src'

$projects = @()
if (Test-Path -LiteralPath $srcRoot -PathType Container) {
    $projects = @(Get-ChildItem -LiteralPath $srcRoot -Filter '*.csproj' -Recurse -File | Where-Object {
        $_.DirectoryName -ne $srcRoot
    })
}

if ($projects.Count -gt 0 -and -not $AllInterop) {
    # Mode A: copy only references declared by src/*/*.csproj
    $copiedRefs = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $copiedGenerated = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)

    foreach ($projFile in $projects) {
        [xml]$project = Get-Content -Raw -LiteralPath $projFile.FullName
        $references = @($project.Project.ItemGroup | ForEach-Object { $_.Reference } | Where-Object { $_ })
        foreach ($reference in $references) {
            $hintPath = [string]$reference.HintPath
            if (-not $hintPath) { continue }
            $normalized = $hintPath.Replace('/', '\')

            $kind = $null
            if ($normalized -match '(^|\\)vendor\\refs\\|^\$\(VendorRefsDir\)\\') {
                $kind = 'refs'
            } elseif ($normalized -match '(^|\\)vendor\\generated\\|^\$\(VendorGeneratedDir\)\\') {
                $kind = 'generated'
            } else {
                continue
            }

            $name = [IO.Path]::GetFileName($normalized)
            $source = if ($kind -eq 'refs') { Join-Path $net6Root $name } else { Join-Path $interopRoot $name }
            if ($kind -eq 'generated' -and -not (Test-Path -LiteralPath $source -PathType Leaf)) {
                $source = Join-Path $net6Root $name
            }
            if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
                throw "Required reference missing for $($projFile.Name): $source"
            }

            $targetDir = if ($kind -eq 'refs') { $refsTarget } else { $generatedTarget }
            New-Item -ItemType Directory -Path $targetDir -Force | Out-Null
            Copy-Item -LiteralPath $source -Destination (Join-Path $targetDir $name) -Force

            if ($kind -eq 'refs') { $null = $copiedRefs.Add($name) } else { $null = $copiedGenerated.Add($name) }
        }
    }

    Write-Output "Mode A (csproj-scoped): copied $($copiedRefs.Count) refs DLL(s) and $($copiedGenerated.Count) generated DLL(s)."
} else {
    # Mode B: copy all DLLs from MelonLoader/net6 and MelonLoader/Il2CppAssemblies
    New-Item -ItemType Directory -Path $refsTarget -Force | Out-Null
    New-Item -ItemType Directory -Path $generatedTarget -Force | Out-Null

    $net6Dlls = @(Get-ChildItem -LiteralPath $net6Root -Filter '*.dll' -File)
    foreach ($dll in $net6Dlls) {
        Copy-Item -LiteralPath $dll.FullName -Destination (Join-Path $refsTarget $dll.Name) -Force
    }

    $interopDlls = @(Get-ChildItem -LiteralPath $interopRoot -Filter '*.dll' -File)
    foreach ($dll in $interopDlls) {
        Copy-Item -LiteralPath $dll.FullName -Destination (Join-Path $generatedTarget $dll.Name) -Force
    }

    Write-Output "Mode B (all): copied $($net6Dlls.Count) refs DLL(s) into vendor/refs and $($interopDlls.Count) generated DLL(s) into vendor/generated."
}

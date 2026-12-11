param(
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string] $Version = '0.1.3',

    [string] $PreviousPublish,

    [string] $IsccPath = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
)

$ErrorActionPreference = 'Stop'
$compiler = (Get-Command $IsccPath -CommandType Application).Source
$project = Join-Path $PSScriptRoot '..\src\RecordSummary.csproj'
$staging = Join-Path $PSScriptRoot ('bin\package-' + [guid]::NewGuid().ToString('N'))
$publish = Join-Path $staging 'publish'
$buildOutput = Join-Path $staging 'build'

function Get-PayloadFiles([string] $Directory) {
    Get-ChildItem -LiteralPath $Directory -File -Recurse | ForEach-Object {
        $relative = $_.FullName.Substring($Directory.Length + 1)
        if ($_.Extension -ne '.pdb' -and !$relative.StartsWith('runtimes\vulkan\linux-x64\', [StringComparison]::OrdinalIgnoreCase)) {
            $relative
        }
    }
}

if ($PreviousPublish) {
    $previous = (Get-Item -LiteralPath $PreviousPublish).FullName.TrimEnd('\')
    $previousExe = Get-Item -LiteralPath (Join-Path $previous 'RecordSummary.exe')
    $fromVersion = ([version]$previousExe.VersionInfo.FileVersion).ToString(3)
    if ([version]$fromVersion -ge [version]$Version) {
        throw 'The previous publish must be older than the new version.'
    }
}

dotnet publish $project -c Release -r win-x64 --self-contained "-p:Version=$Version" "-p:OutputPath=$buildOutput" -o $publish
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed (exit code $LASTEXITCODE)."
}

$script = Join-Path $PSScriptRoot 'RecordSummary.iss'
& $compiler /Qp "/DAppVersion=$Version" "/DPublishDir=$publish" $script
if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup failed (exit code $LASTEXITCODE)."
}

if ($PreviousPublish) {
    $files = @(Get-PayloadFiles $publish)
    $removed = @(Get-PayloadFiles $previous | Where-Object { $_ -notin $files })
    if ($removed.Count -gt 0) {
        Write-Warning 'Some files were removed. Ship the full installer for this upgrade.'
        return
    }

    $update = Join-Path $staging 'update'
    foreach ($relative in $files) {
        $old = Join-Path $previous $relative
        $new = Join-Path $publish $relative
        if ((Test-Path -LiteralPath $old) -and
            ((Get-FileHash -LiteralPath $old).Hash -eq (Get-FileHash -LiteralPath $new).Hash)) { continue }
        $target = Join-Path $update $relative
        New-Item -ItemType Directory -Force -Path (Split-Path $target) | Out-Null
        Copy-Item -LiteralPath $new -Destination $target
    }

    & $compiler /Qp "/DAppVersion=$Version" "/DFromVersion=$fromVersion" "/DPublishDir=$update" $script
    if ($LASTEXITCODE -ne 0) {
        throw "Inno Setup update package failed (exit code $LASTEXITCODE)."
    }
}

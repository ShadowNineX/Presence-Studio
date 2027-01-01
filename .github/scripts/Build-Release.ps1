#Requires -Version 7.0
param(
    [Parameter(Mandatory)] [string] $Tag,
    [string] $OutputPath = 'dist/PresenceStudio-win-x64.exe'
)

$ErrorActionPreference = 'Stop'
if ($Tag -cnotmatch '\Av[1-9][0-9]{0,4}\.(?:0|[1-9][0-9]{0,4})\.(?:0|[1-9][0-9]{0,4})\z') {
    throw 'Use a stable vMAJOR.MINOR.PATCH tag with a positive major version.'
}
$release = $Tag.Substring(1)
$version = [version]"$release.0"
if ($version.Major -gt 65535 -or $version.Minor -gt 65535 -or $version.Build -gt 65535) {
    throw 'Windows file version components cannot exceed 65535.'
}
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
if ([IO.Path]::GetFileName($output) -cne 'PresenceStudio-win-x64.exe') {
    throw 'The updater expects the asset name PresenceStudio-win-x64.exe.'
}

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$project = Join-Path $root 'src/PresenceStudio/PresenceStudio.csproj'
$work = New-Item -ItemType Directory -Path (Join-Path $root "artifacts/release-$([guid]::NewGuid().ToString('N'))")
try {
    $layout = Join-Path $work.FullName 'publish'
    $arguments = @(
        'publish', $project, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
        '-p:StudioPortableRelease=true', "-p:Version=$release",
        '--artifacts-path', (Join-Path $work.FullName 'dotnet'), '-o', $layout
    )
    dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw 'The portable Presence Studio publish failed.' }

    $exe = Join-Path $layout 'PresenceStudio.exe'
    $payload = @(Get-ChildItem -LiteralPath $layout -Recurse -File -Force |
        Where-Object Extension -NE '.pdb')
    if ($payload.Count -ne 1 -or $payload[0].FullName -cne $exe) {
        $names = $payload | ForEach-Object { [IO.Path]::GetRelativePath($layout, $_.FullName) }
        throw "Expected a single PresenceStudio.exe. Publish output: $($names -join ', ')."
    }

    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
    if ([version]$info.FileVersion -ne $version -or ($info.ProductVersion -split '\+', 2)[0] -cne $release) {
        throw "PresenceStudio.exe does not report release version $release."
    }
    if (Test-Path -LiteralPath (Join-Path $root '.git')) {
        $commit = git -C $root rev-parse HEAD
        if ($LASTEXITCODE -ne 0 -or $info.ProductVersion -cne "$release+$commit") {
            throw 'PresenceStudio.exe does not identify the checked-out Git commit.'
        }
    }

    $stream = [IO.File]::OpenRead($exe)
    try {
        $reader = [Reflection.PortableExecutable.PEReader]::new($stream)
        try {
            if ($reader.PEHeaders.CoffHeader.Machine -ne [Reflection.PortableExecutable.Machine]::Amd64) {
                throw 'PresenceStudio.exe is not an x64 executable.'
            }
        } finally {
            $reader.Dispose()
        }
    } finally {
        $stream.Dispose()
    }

    $null = [IO.Directory]::CreateDirectory((Split-Path -Parent $output))
    Copy-Item -LiteralPath $exe -Destination $output
} finally {
    # Only this invocation's new, private build directory belongs to us.
    if ($work.Parent.FullName -ceq (Join-Path $root 'artifacts') -and $work.Name -cmatch '^release-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $work.FullName -Recurse -Force
    }
}

$sha256 = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Output "Built Presence Studio $Tag (x64), SHA-256 $sha256"
if ($env:GITHUB_OUTPUT) {
    "sha256=$sha256" >> $env:GITHUB_OUTPUT
}

#Requires -Version 7.0
param(
    [Parameter(Mandatory)] [string] $Tag,
    [string] $Repository = 'ShadowNineX/Presence-Studio',
    [string] $OutputPath = 'dist/PresenceStudio-win-x64.msix'
)

$ErrorActionPreference = 'Stop'
if ($Tag -cnotmatch '\Av[1-9][0-9]{0,4}\.(?:0|[1-9][0-9]{0,4})\.(?:0|[1-9][0-9]{0,4})\z') {
    throw 'Use a stable vMAJOR.MINOR.PATCH tag with a positive major version.'
}
$release = $Tag.Substring(1)
$version = [version]"$release.0"
if ($version.Major -gt 65535 -or $version.Minor -gt 65535 -or $version.Build -gt 65535) {
    throw 'MSIX version components cannot exceed 65535.'
}
if ($Repository -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_][A-Za-z0-9._-]{0,99}\z') {
    throw 'Use a GitHub repository in owner/name form.'
}
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
if ([IO.Path]::GetFileName($output) -cne 'PresenceStudio-win-x64.msix') {
    throw 'The updater expects the asset name PresenceStudio-win-x64.msix.'
}
if (Test-Path -LiteralPath $output) { throw 'Choose a new output directory to avoid overwriting an existing MSIX.' }

$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$project = Join-Path $root 'src/PresenceStudio/PresenceStudio.csproj'
[xml] $manifest = Get-Content -LiteralPath (Join-Path $root 'packaging/AppxManifest.xml') -Raw
$manifest.Package.Identity.Version = $version.ToString(4)
if ($env:PRESENCE_STUDIO_PUBLISHER) {
    $manifest.Package.Identity.Publisher = $env:PRESENCE_STUDIO_PUBLISHER
}

# Keep publish inputs separate from both the ordinary build and any previous release.
$work = (New-Item -ItemType Directory -Path (Join-Path $root 'artifacts/msix-build')).FullName
$layout = Join-Path $work 'layout'
$package = Join-Path $work 'PresenceStudio-win-x64.msix'
$build = Join-Path $work 'dotnet'
dotnet publish $project -c Release -r win-x64 --self-contained true --artifacts-path $build -o $layout `
    "-p:Version=$release" "-p:ReleaseRepository=$Repository" -p:DebugType=None
if ($LASTEXITCODE -ne 0) { throw 'The x64 publish failed.' }

$assembly = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $layout 'PresenceStudio.dll'))
if ($assembly.Version -ne $version) { throw 'The assembly version does not match the release tag.' }

# Use the Windows SDK already restored for this project, including custom NuGet package locations.
$intermediate = Join-Path $build 'obj/PresenceStudio'
$assets = Get-Content -LiteralPath (Join-Path $intermediate 'project.assets.json') -Raw | ConvertFrom-Json -AsHashtable
$tools = @($assets.libraries.Keys | Where-Object { $_ -like 'Microsoft.Windows.SDK.BuildTools/*' })
if ($tools.Count -ne 1) { throw 'Expected one Windows SDK BuildTools package.' }
$sdk = $assets.packageFolders.Keys | ForEach-Object {
    Get-ChildItem -Path (Join-Path $_ "$($assets.libraries[$tools[0]].path)/bin/*/x64/makeappx.exe") -ErrorAction SilentlyContinue
} | Select-Object -First 1 -ExpandProperty DirectoryName
if (-not $sdk) { throw 'The restored Windows SDK does not contain x64 MakeAppx.' }

# The unpackaged .pri uses the assembly name. Also index the same XAML resources for the MSIX identity.
$manifest.Save((Join-Path $layout 'AppxManifest.xml'))
$config = Get-ChildItem -LiteralPath $intermediate -Recurse -Filter priconfig.xml
if (@($config).Count -ne 1) { throw 'Expected one WinUI resource configuration.' }
& (Join-Path $sdk 'makepri.exe') new /pr (Split-Path -Parent $project) /cf $config.FullName `
    /mn (Join-Path $layout 'AppxManifest.xml') /of (Join-Path $layout 'resources.pri') | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Could not index packaged WinUI resources.' }
& (Join-Path $sdk 'makeappx.exe') pack /d $layout /p $package /h SHA256 /no | Select-Object -Last 5
if ($LASTEXITCODE -ne 0) { throw 'MakeAppx failed to package Presence Studio.' }

$archive = [IO.Compression.ZipFile]::OpenRead($package)
try {
    $reader = [IO.StreamReader]::new($archive.GetEntry('AppxManifest.xml').Open())
    try { [xml] $packed = $reader.ReadToEnd() } finally { $reader.Dispose() }
    $identity = $packed.Package.Identity
    if ($identity.Name -cne 'ShadowNineX.PresenceStudio' -or $identity.ProcessorArchitecture -cne 'x64' -or
        $identity.Publisher -cne $manifest.Package.Identity.Publisher -or $identity.Version -cne $version.ToString(4)) {
        throw 'Unexpected packaged identity or version.'
    }
    foreach ($file in 'PresenceStudio.exe', 'PresenceStudio.dll', 'coreclr.dll', 'Microsoft.WindowsAppRuntime.dll',
             'Microsoft.ui.xaml.dll', 'App.xbf', 'MainWindow.xbf', 'MainPage.xbf', 'PresenceStudio.pri',
             'resources.pri', 'Assets/AppIcon.ico', 'Assets/Signal.png', 'Assets/Dusk.svg') {
        if (-not $archive.GetEntry($file).Length) { throw "Missing payload file $file." }
    }
} finally {
    $archive.Dispose()
}

$null = [IO.Directory]::CreateDirectory((Split-Path -Parent $output))
[IO.File]::Copy($package, $output, $false)
$sha256 = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Output "Built unsigned Presence Studio $Tag (x64), SHA-256 $sha256"
if ($env:GITHUB_OUTPUT) {
    "sha256=$sha256" >> $env:GITHUB_OUTPUT
    "signtool=$(Join-Path $sdk 'signtool.exe')" >> $env:GITHUB_OUTPUT
}

# Only the new, private build directory belongs to this invocation.
if ($work -ceq [IO.Path]::GetFullPath((Join-Path $root 'artifacts/msix-build')) -and
    -not $output.StartsWith("$work\", [StringComparison]::OrdinalIgnoreCase)) {
    Remove-Item -LiteralPath $work -Recurse -Force
}

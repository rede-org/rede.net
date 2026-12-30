<#
.SYNOPSIS
    Builds the runtime and the console binding, and installs them with the console capability in the shared Rede folder.

.DESCRIPTION
    1. Publishes rede-net as a self-contained single file, and the console binding.
    2. Lays out the three packages with their manifests under artifacts/install, then checks them there: the runner's
       manifest is written from its `version --json`, and
       two example programs must print what they should.
    3. Installs each one, replacing only an earlier install of the same version:
         Windows: %LOCALAPPDATA%\Rede\
         Others:  ~/.local/share/rede/
           runtimes/rede.net/<version>/            rede.runtime.json and the runner
           bindings/rede.net.console/<version>/    rede.binding.json and the binding's assembly
           capabilities/rede.console/<version>/    rede.capability.json and its declarations (a stand-in)
       A tool may read these folders at any moment, so each is copied beside its final place and then renamed.

    Works in Windows PowerShell 5.1 and PowerShell 7.

.EXAMPLE
    ./eng/install-local.ps1
    ./eng/install-local.ps1 -InstallRoot C:\temp\rede    # somewhere else, to look at the result
#>
[CmdletBinding()]
param(
    # Runtime identifier; defaults to the current Windows architecture. Required on other operating systems.
    [string] $Rid = '',

    # The folder that holds runtimes, bindings and capabilities; defaults to the one described above.
    [string] $InstallRoot = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$onWindows = [System.Environment]::OSVersion.Platform -eq [System.PlatformID]::Win32NT
if (-not $Rid) {
    if (-not $onWindows) { throw 'Pass -Rid (e.g. linux-x64, osx-arm64) on this operating system.' }
    $Rid = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
}
if (-not $InstallRoot) {
    $InstallRoot = if ($onWindows) { Join-Path $env:LOCALAPPDATA 'Rede' } else { Join-Path $HOME '.local/share/rede' }
}
# .NET resolves relative paths against another folder than PowerShell does.
$InstallRoot = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($InstallRoot)

function Publish-Project([string] $Name, [string] $Destination, [string[]] $Options) {
    Write-Host "Publishing $Name..."
    & dotnet publish (Join-Path $repoRoot "src/$Name/$Name.csproj") -c Release -o $Destination --nologo -v quiet -p:DebugType=none -p:PublishDocumentationFiles=false @Options
    if ($LASTEXITCODE -ne 0) { throw "Publishing $Name failed with exit code $LASTEXITCODE." }
}

# ConvertFrom-Json in Windows PowerShell doesn't accept the comments that Rede's JSON files may have.
function Read-Manifest([string] $Path) {
    ((Get-Content $Path -Encoding UTF8) -notmatch '^\s*//') -join "`n" | ConvertFrom-Json
}

# 1. Publish into the staged packages.
$staging = Join-Path $repoRoot 'artifacts/install'
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
$stagedRuntime = Join-Path $staging 'runtime'
$stagedBinding = Join-Path $staging 'binding'
$stagedCapability = Join-Path $staging 'capability'
Publish-Project 'Rede.Net.Cli' $stagedRuntime @('-r', $Rid, '--self-contained', 'true', '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true')
Publish-Project 'Rede.Net.Bindings.Console' $stagedBinding @()
Copy-Item (Join-Path $repoRoot 'capabilities/console') $stagedCapability -Recurse

# 2. Write the runtime's manifest from what the runner says about itself, and check that the packages work together.
$command = if ($Rid -like 'win-*') { 'rede-net.exe' } else { 'rede-net' }
$runner = Join-Path $stagedRuntime $command
$facts = & $runner version --json | ConvertFrom-Json
if ($LASTEXITCODE -ne 0) { throw "The published runner failed to run (exit code $LASTEXITCODE)." }
$manifest = @"
{
  "schemaVersion": 1,
  "id": "$($facts.id)",
  "version": "$($facts.version)",
  "displayName": "Rede.Net (interpreter)",
  "bytecodeVersions": [$($facts.bytecodeVersions -join ', ')],
  "languageVersions": ["$($facts.languageVersions -join '", "')"],
  "bindingContractVersions": [$($facts.bindingContractVersions -join ', ')],
  "platforms": ["$Rid"],
  "run": {
    "command": "$command",
    "arguments": ["run", "{program}", "{bindings...}"],
    "contextArguments": ["--contexts", "{contexts}"]
  }
}

"@
# No byte-order mark, and the same line endings whatever this script was checked out with.
[System.IO.File]::WriteAllText((Join-Path $stagedRuntime 'rede.runtime.json'), $manifest.Replace("`r`n", "`n"))

# The first is in language 0.1.0. The second uses what 0.2.0 added.
$examples = [ordered]@{ 'hello-world/hello.redebc' = 'Hello World!'; 'order-total/order-total.redebc' = '3 items cost 15.' }
foreach ($example in $examples.Keys) {
    $output = & $runner run (Join-Path $repoRoot "tests/Rede.Net.Tests/Fixtures/$example") $stagedBinding
    if ($LASTEXITCODE -ne 0 -or $output -ne $examples[$example]) { throw "$example failed (exit code $LASTEXITCODE): $output" }
}

# 3. Install.
function Install-Package([string] $Kind, [string] $Source, [string] $ManifestName) {
    $facts = Read-Manifest (Join-Path $Source $ManifestName)
    $target = Join-Path $InstallRoot "$Kind/$($facts.id)/$($facts.version)"
    $incoming = "$target.incoming"
    $outgoing = "$target.outgoing"
    foreach ($leftover in $incoming, $outgoing) {
        if (Test-Path $leftover) { Remove-Item $leftover -Recurse -Force }
    }
    New-Item -ItemType Directory -Force -Path (Split-Path $target) | Out-Null
    Copy-Item $Source $incoming -Recurse
    # Directory.Move renames or fails. Move-Item would go on to move files one by one, leaving half a package.
    if (Test-Path $target) {
        try { [System.IO.Directory]::Move($target, $outgoing) }
        catch {
            Remove-Item $incoming -Recurse -Force
            throw "Can't replace '$target'. Close any Rede program that is still running, then try again. $_"
        }
    }
    [System.IO.Directory]::Move($incoming, $target)
    if (Test-Path $outgoing) { Remove-Item $outgoing -Recurse -Force }
    Write-Host "Installed $($facts.id) $($facts.version) to $target"
}

Install-Package 'capabilities' $stagedCapability 'rede.capability.json'
Install-Package 'runtimes' $stagedRuntime 'rede.runtime.json'
Install-Package 'bindings' $stagedBinding 'rede.binding.json'

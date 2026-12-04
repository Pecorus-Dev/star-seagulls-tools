param(
    [string]$OutputDirectory = '.publisher/web-app',
    [switch]$SelfContained
)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $publisherGit = (Get-Command git.exe -CommandType Application -ErrorAction Stop).Source
    $publisherSsh = (Get-Command ssh.exe -CommandType Application -ErrorAction Stop).Source
    $publisherOutput = if ([System.IO.Path]::IsPathRooted($OutputDirectory)) { [System.IO.Path]::GetFullPath($OutputDirectory) } else { [System.IO.Path]::GetFullPath((Join-Path $PWD $OutputDirectory)) }
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
    $env:DOTNET_CLI_HOME = Join-Path $PWD '.publisher/dotnet-home'
    $env:NUGET_PACKAGES = Join-Path $PWD '.publisher/nuget'
    if ($SelfContained) {
        dotnet publish Publisher.Web/Publisher.Web.csproj -c Release -r win-x64 --self-contained true -o $publisherOutput
    } else {
        dotnet publish Publisher.Web/Publisher.Web.csproj -c Release --no-self-contained -o $publisherOutput
    }
    if ($LASTEXITCODE -ne 0) { throw 'Publisher Web build failed.' }
    $publisherTools = [ordered]@{ gitExecutable = $publisherGit; sshExecutable = $publisherSsh }
    [System.IO.File]::WriteAllText((Join-Path $publisherOutput 'publisher-tools.json'), ($publisherTools | ConvertTo-Json), [System.Text.UTF8Encoding]::new($false))
    Write-Output (Join-Path $publisherOutput 'Publisher.Web.exe')
} finally { Pop-Location }

param([string]$OutputDirectory = '.publisher/app')
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $publisherGit = (Get-Command git.exe -CommandType Application -ErrorAction Stop).Source
    $publisherSsh = (Get-Command ssh.exe -CommandType Application -ErrorAction Stop).Source
    if ([System.IO.Path]::IsPathRooted($OutputDirectory)) { $publisherOutput = [System.IO.Path]::GetFullPath($OutputDirectory) }
    else { $publisherOutput = [System.IO.Path]::GetFullPath((Join-Path $PWD $OutputDirectory)) }
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
    $env:DOTNET_CLI_HOME = Join-Path $PWD '.publisher/dotnet-home'
    $env:NUGET_PACKAGES = Join-Path $PWD '.publisher/nuget'
    dotnet publish publisher/Publisher.Windows/Publisher.Windows.csproj -c Release --no-self-contained --no-restore -o $publisherOutput
    if ($LASTEXITCODE -ne 0) { throw 'Publisher build failed.' }
    $publisherTools = [ordered]@{ gitExecutable = $publisherGit; sshExecutable = $publisherSsh }
    [System.IO.File]::WriteAllText((Join-Path $publisherOutput 'publisher-tools.json'), ($publisherTools | ConvertTo-Json), [System.Text.UTF8Encoding]::new($false))
    Write-Output (Join-Path $publisherOutput 'Publisher.Windows.exe')
} finally { Pop-Location }

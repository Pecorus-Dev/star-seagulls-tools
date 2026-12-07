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
    # Keep a complete private tool distribution, including helpers, LFS and license notices.
    # An absolute path into a versioned Codex runtime stops working when that runtime is upgraded.
    $publisherGitRoot = Split-Path (Split-Path $publisherGit)
    if (-not (Test-Path -LiteralPath (Join-Path $publisherGitRoot 'LICENSE.txt'))) { throw 'Git distribution license missing; refusing an incomplete portable copy.' }
    $publisherPortableRoot = Join-Path $publisherOutput 'tools/git'
    $publisherSourceRoot = [System.IO.Path]::GetFullPath($publisherGitRoot)
    $publisherTargetRoot = [System.IO.Path]::GetFullPath($publisherPortableRoot)
    if (-not $publisherTargetRoot.Equals($publisherSourceRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        if ($publisherTargetRoot.StartsWith($publisherSourceRoot.TrimEnd('\') + '\', [System.StringComparison]::OrdinalIgnoreCase)) { throw 'Portable Git output must remain outside its source distribution.' }
        $publisherFiles = @(Get-ChildItem -LiteralPath $publisherSourceRoot -File -Recurse)
        foreach ($publisherFile in $publisherFiles) {
            $publisherRelative = [System.IO.Path]::GetRelativePath($publisherSourceRoot, $publisherFile.FullName)
            $publisherDestination = Join-Path $publisherTargetRoot $publisherRelative
            [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($publisherDestination)) | Out-Null
            [System.IO.File]::Copy($publisherFile.FullName, $publisherDestination, $true)
        }
    }
    $publisherBundledGit = Join-Path $publisherPortableRoot 'cmd/git.exe'
    & $publisherBundledGit --version
    if ($LASTEXITCODE -ne 0) { throw 'Portable Git does not start.' }
    & $publisherBundledGit lfs version
    if ($LASTEXITCODE -ne 0) { throw 'Portable Git LFS does not start.' }
    $publisherTools = [ordered]@{ gitExecutable = 'tools/git/cmd/git.exe'; sshExecutable = $publisherSsh }
    [System.IO.File]::WriteAllText((Join-Path $publisherOutput 'publisher-tools.json'), ($publisherTools | ConvertTo-Json), [System.Text.UTF8Encoding]::new($false))
    Write-Output (Join-Path $publisherOutput 'Publisher.Web.exe')
} finally { Pop-Location }

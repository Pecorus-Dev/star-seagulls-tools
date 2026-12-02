param(
    [Parameter(Mandatory)][string]$PackageDirectory,
    [Parameter(Mandatory)][string]$OutputPath
)
$ErrorActionPreference = 'Stop'
$publisherPackageRoot = [IO.Path]::GetFullPath($PackageDirectory)
$publisherReportPath = [IO.Path]::GetFullPath($OutputPath)
if (Test-Path -LiteralPath $publisherReportPath) { throw 'Le rapport existe déjà ; choisir un nouveau chemin.' }
for ($publisherParent = [IO.DirectoryInfo]::new([IO.Path]::GetDirectoryName($publisherReportPath)); $null -ne $publisherParent; $publisherParent = $publisherParent.Parent) {
    if (Test-Path -LiteralPath (Join-Path $publisherParent.FullName '.git')) { throw 'Conserver les rapports réels hors des dépôts Git.' }
}
$publisherManifest = Get-Content -LiteralPath (Join-Path $publisherPackageRoot 'manifest.json') -Raw | ConvertFrom-Json
if ($publisherManifest.schema -ne 'star-seagulls.publisher-experiment/1' -or $null -ne $publisherManifest.steam -or $publisherManifest.experiment.status -ne 'unverified') { throw 'Ce rapport concerne uniquement un essai privé non qualifié.' }
$publisherReport = Get-Content -LiteralPath (Join-Path $publisherPackageRoot 'private-report.json') -Raw | ConvertFrom-Json
function Encode-PublisherHtml([object]$Value) { [Net.WebUtility]::HtmlEncode([string]$Value) }
$publisherRows = foreach ($publisherFile in $publisherManifest.files) {
    $publisherPayload = [IO.Path]::GetFullPath((Join-Path $publisherPackageRoot $publisherFile.download))
    if (!$publisherPayload.StartsWith(($publisherPackageRoot.TrimEnd('\') + '\'), [StringComparison]::OrdinalIgnoreCase)) { throw 'Chemin de contenu hors du paquet.' }
    $publisherInfo = Get-Item -LiteralPath $publisherPayload
    if ($publisherInfo.Length -ne $publisherFile.size -or (Get-FileHash -LiteralPath $publisherPayload -Algorithm SHA256).Hash.ToLowerInvariant() -ne $publisherFile.sha256) { throw 'Le paquet a été altéré.' }
    '<tr><td>' + (Encode-PublisherHtml $publisherFile.path) + '</td><td>' + (Encode-PublisherHtml $publisherFile.usage) + '</td><td>' + (Encode-PublisherHtml $publisherFile.size) + '</td><td class="hash">' + (Encode-PublisherHtml $publisherFile.sha256) + '</td></tr>'
}
$publisherExcludedRows = foreach ($publisherDifference in $publisherReport.differences | Where-Object status -eq 'excluded') {
    '<tr><td>' + (Encode-PublisherHtml $publisherDifference.path) + '</td><td>' + (Encode-PublisherHtml $publisherDifference.reason) + '</td></tr>'
}
$publisherManifestHash = (Get-FileHash -LiteralPath (Join-Path $publisherPackageRoot 'manifest.json') -Algorithm SHA256).Hash.ToLowerInvariant()
$publisherOriginalText = ''
$publisherReceiptPath = Join-Path $publisherPackageRoot 'private-pilot-receipt.json'
if (Test-Path -LiteralPath $publisherReceiptPath) {
    $publisherReceipt = Get-Content -LiteralPath $publisherReceiptPath -Raw | ConvertFrom-Json
    if ($publisherReceipt.manifestSha256 -ne $publisherManifestHash) { throw 'Le reçu ne correspond pas au manifeste.' }
    if ($publisherReceipt.originalComparison.state -eq 'same-admitted-files') {
        $publisherOriginalText = '<p>La baseline et le dossier original conservé ont les mêmes contenus pour les ' + (Encode-PublisherHtml $publisherReceipt.originalComparison.baselineFiles) + ' fichiers admis. Cette égalité locale ne prouve pas encore leur identité Steam.</p>'
    }
}
$publisherHtml = @"
<!doctype html>
<html lang="fr"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Publisher — premier essai privé</title>
<style>body{font:clamp(16px,1vw,22px)/1.5 system-ui,sans-serif;background:#f5f7fa;color:#172237;margin:3vw}main{max-width:1500px;margin:auto}h1{line-height:1.2}.notice{padding:1em;border-left:6px solid #b36a00;background:#fff0d4}table{border-collapse:collapse;width:100%;background:white}th,td{text-align:left;padding:.7em;border-bottom:1px solid #d6dde5;vertical-align:top}th{background:#e8eef5}.hash,code{overflow-wrap:anywhere;word-break:break-word}dt{font-weight:bold}dd{margin:0 0 .7em}footer{margin-top:2em}</style>
<main><h1>Premier paquet réel privé</h1>
<div class="notice"><strong>Référence Steam non vérifiée — publication interdite.</strong><p>Ce résultat permet d'examiner les différences. Il n'installe rien et n'a été publié sur aucun serveur.</p></div>
<h2>Sources figées</h2><dl><dt>Version privée</dt><dd>$(Encode-PublisherHtml $publisherManifest.version)</dd><dt>Baseline Git</dt><dd><code>$(Encode-PublisherHtml $publisherManifest.experiment.baseline.identity)</code></dd><dt>Publication du jeu — commit</dt><dd><code>$(Encode-PublisherHtml $publisherManifest.candidateCommit)</code></dd></dl>
$publisherOriginalText
<h2>Contenu : $($publisherManifest.files.Count) fichiers — $($publisherReport.downloadBytes) octets</h2>
<p>shared : client multijoueur et Solo ; solo : serveur local. Les archives modifiées restent des fichiers complets.</p>
<table><thead><tr><th>Fichier</th><th>Usage</th><th>Octets</th><th>SHA-256 vérifié</th></tr></thead><tbody>$($publisherRows -join "`n")</tbody></table>
<h2>Fichiers exclus</h2><table><thead><tr><th>Chemin</th><th>Motif</th></tr></thead><tbody>$($publisherExcludedRows -join "`n")</tbody></table>
<h2>Traçabilité</h2><p>Manifeste SHA-256 : <code>$publisherManifestHash</code></p><p>Dossier privé : <code>$(Encode-PublisherHtml $publisherPackageRoot)</code></p>
<footer>Les empreintes des contenus ont été recalculées lors de la production de ce rapport. La qualification Steam et la recette du jeu restent distinctes de ce contrôle. Un build Steam plus récent ne remplace pas automatiquement la baseline choisie.</footer></main></html>
"@
[IO.File]::WriteAllText($publisherReportPath, $publisherHtml, [Text.UTF8Encoding]::new($false))
Write-Output $publisherReportPath

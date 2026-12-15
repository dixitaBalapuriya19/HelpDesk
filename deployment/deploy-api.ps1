<#
  Deploys HelpDesk.API to MonsterASP with Web Deploy.

  Credentials are read from HelpDesk.API\Properties\PublishProfiles\monsterasp.publishSettings
  (git-ignored), a plain key=value file:

      SITE=site12345
      PASSWORD=<password from Control Panel > Websites > your site > Deploy > Visual Studio access>

  Safety:
  - appsettings*.json are never uploaded or overwritten (server keeps its own settings).
  - Nothing on the server is deleted (DoNotDeleteRule), so App_Data/Attachments and logs survive.
  - The app is taken offline during the copy (AppOffline rule) so locked DLLs don't break the upload.
#>
param(
    [string]$CredentialsFile = (Join-Path $PSScriptRoot '..\HelpDesk.API\Properties\PublishProfiles\monsterasp.publishSettings'),
    [string]$HealthUrl = 'https://helpdeskapp.runasp.net/api/health'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..')

if (-not (Test-Path $CredentialsFile)) {
    throw "Credentials file not found: $CredentialsFile"
}

$settings = @{}
Get-Content $CredentialsFile | Where-Object { $_ -match '^\s*([A-Za-z_]+)\s*=\s*(.*?)\s*$' } | ForEach-Object {
    $settings[$Matches[1].ToUpperInvariant()] = $Matches[2]
}

$site = $settings['SITE']
$password = $settings['PASSWORD']
if ([string]::IsNullOrWhiteSpace($site) -or [string]::IsNullOrWhiteSpace($password)) {
    throw 'SITE and PASSWORD must both be set in the credentials file.'
}
$login = if ($settings['LOGIN']) { $settings['LOGIN'] } else { $site }
$destUrl = "https://$site.siteasp.net:8172/msdeploy.axd?site=$site"

$msdeploy = @(
    'C:\Program Files\IIS\Microsoft Web Deploy V3\msdeploy.exe',
    'C:\Program Files (x86)\IIS\Microsoft Web Deploy V3\msdeploy.exe'
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $msdeploy) {
    throw 'msdeploy.exe not found. Install it with: winget install --id Microsoft.WebDeploy --exact'
}

$publishDir = Join-Path ([System.IO.Path]::GetTempPath()) ("helpdesk-api-publish-" + [guid]::NewGuid().ToString('N'))

try {
    Write-Host "Publishing HelpDesk.API (Release) ..."
    & dotnet publish (Join-Path $repoRoot 'HelpDesk.API') -c Release -o $publishDir --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)." }

    Get-ChildItem $publishDir -Filter 'appsettings*.json' | Remove-Item -Force

    Write-Host "Deploying to $site via Web Deploy ..."
    $msdeployArgs = @(
        '-verb:sync',
        "-source:contentPath=$publishDir",
        "-dest:contentPath=$site,computerName=$destUrl,userName=$login,password=$password,authtype=Basic,includeAcls=False",
        '-allowUntrusted',
        '-enableRule:AppOffline',
        '-enableRule:DoNotDeleteRule',
        '-skip:objectName=filePath,absolutePath=appsettings.*\.json$',
        '-disableLink:AppPoolExtension',
        '-disableLink:ContentExtension',
        '-disableLink:CertificateExtension'
    )
    & $msdeploy @msdeployArgs 2>&1 | ForEach-Object { ($_ -as [string]).Replace($password, '***') }
    if ($LASTEXITCODE -ne 0) { throw "msdeploy failed ($LASTEXITCODE)." }
}
finally {
    if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
}

Write-Host "Checking $HealthUrl ..."
for ($i = 1; $i -le 6; $i++) {
    try {
        $response = Invoke-WebRequest -Uri $HealthUrl -UseBasicParsing -TimeoutSec 30
        Write-Host "Health: $($response.StatusCode) $($response.Content)"
        exit 0
    }
    catch {
        Write-Host "Attempt ${i}: $($_.Exception.Message)"
        Start-Sleep -Seconds 5
    }
}
throw 'Deployment finished but the health check did not succeed.'

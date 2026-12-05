# SSAY Care MSI'ını üretir (ADR-0021 §10): dört uygulamayı tek klasöre kendi kendine yeten (self-contained) olarak
# yayımlar, sonra installer/ projesini derler. Sistemde hiçbir şey kurmaz; çıktı artifacts/ altına yazılır.
# İmzalama bu betikte yoktur: .github/workflows/release.yml yayımlanan ikilileri MSI'dan önce, MSI'ı da sonra imzalar.
param(
    [ValidateSet('x64', 'arm64')]
    [string]$Platform = 'x64',
    [string]$Version = '0.1.0',
    [switch]$SkipPublish
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$rid = "win-$Platform"
$publish = Join-Path $root "artifacts\publish\$rid\"
$projects = @(
    'src\SsayCare.Engine\SsayCare.Engine.csproj',
    'src\SsayCare.App\SsayCare.App.csproj',
    'src\SsayCare.Tray\SsayCare.Tray.csproj',
    'src\SsayCare.Cli\SsayCare.Cli.csproj'
)

if (-not $SkipPublish) {
    if (Test-Path -LiteralPath $publish) {
        Remove-Item -LiteralPath $publish -Recurse -Force
    }

    foreach ($project in $projects) {
        # WPF kırpmayı (trimming) desteklemez; tek klasörde aynı çalışma zamanını paylaşırlar.
        & dotnet publish (Join-Path $root $project) -c Release -r $rid --self-contained true -p:Version=$Version -o $publish
        if ($LASTEXITCODE -ne 0) { throw "Yayımlama başarısız: $project" }
    }
}

& dotnet build (Join-Path $root 'installer\SsayCare.Installer.wixproj') -c Release `
    -p:InstallerPlatform=$Platform -p:Platform=$Platform -p:ProductVersion=$Version -p:PublishDir=$publish `
    -o (Join-Path $root "artifacts\installer\$Platform")
if ($LASTEXITCODE -ne 0) { throw 'MSI derlemesi başarısız.' }

Get-ChildItem (Join-Path $root "artifacts\installer\$Platform") -Filter *.msi | ForEach-Object {
    Write-Host ("{0} ({1:N1} MB)" -f $_.FullName, ($_.Length / 1MB))
}

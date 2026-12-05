# Simurg kurulumunu üretir (ADR-0021 §10, ADR-0022): dört uygulamayı tek klasöre kendi kendine yeten (self-contained)
# olarak yayımlar, MSI'ı (installer/) derler, sonra MSI'ı Setup.exe'ye (installer/bundle/) sarar. Sistemde hiçbir şey
# kurmaz; çıktı artifacts/installer/<platform>/ altına yazılır:
#   Simurg-Setup-<sürüm>-<platform>.exe   kullanıcıya verilen kurulum
#   <kültür>\Simurg-<sürüm>-<platform>.msi  kurumsal dağıtım / sessiz kurulum için
# İmzalama bu betikte yoktur: .github/workflows/release.yml ikilileri, MSI'ı ve Setup.exe'yi (motoru dahil) imzalar;
# bu yüzden -SkipBundle (MSI'a kadar) ve -BundleOnly (yalnızca Setup.exe) adımları ayrıdır.
param(
    [ValidateSet('x64', 'arm64')]
    [string]$Platform = 'x64',
    [string]$Version = '0.1.0',
    [ValidateSet('tr-TR', 'en-US')]
    [string]$Culture = 'tr-TR',
    [switch]$SkipPublish,
    [switch]$SkipBundle,
    [switch]$BundleOnly
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$rid = "win-$Platform"
$publish = Join-Path $root "artifacts\publish\$rid\"
$output = Join-Path $root "artifacts\installer\$Platform"
$msi = Join-Path $output "$Culture\Simurg-$Version-$Platform.msi"
$projects = @(
    'src\SsayCare.Engine\SsayCare.Engine.csproj',
    'src\SsayCare.App\SsayCare.App.csproj',
    'src\SsayCare.Tray\SsayCare.Tray.csproj',
    'src\SsayCare.Cli\SsayCare.Cli.csproj',
    'src\SsayCare.Uninstaller\SsayCare.Uninstaller.csproj'
)

if (-not $BundleOnly) {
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

    # Kültür verildiğinde WiX çıktıyı <çıktı>\<kültür>\ altına yazar.
    & dotnet build (Join-Path $root 'installer\SsayCare.Installer.wixproj') -c Release `
        -p:InstallerPlatform=$Platform -p:Platform=$Platform -p:ProductVersion=$Version -p:PublishDir=$publish `
        -p:InstallerCulture=$Culture -o $output
    if ($LASTEXITCODE -ne 0) { throw 'MSI derlemesi başarısız.' }
}

if (-not $SkipBundle) {
    if (-not (Test-Path -LiteralPath $msi)) { throw "MSI bulunamadı: $msi" }

    & dotnet build (Join-Path $root 'installer\bundle\SsayCare.Bundle.wixproj') -c Release `
        -p:InstallerPlatform=$Platform -p:Platform=$Platform -p:ProductVersion=$Version -p:MsiPath=$msi -o $output
    if ($LASTEXITCODE -ne 0) { throw 'Setup.exe derlemesi başarısız.' }
}

Get-ChildItem $output -Recurse -Include *.msi, *.exe | ForEach-Object {
    Write-Host ("{0} ({1:N1} MB)" -f $_.FullName, ($_.Length / 1MB))
}

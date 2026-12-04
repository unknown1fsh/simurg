# strings.tsv (key<TAB>en<TAB>tr) → Strings.resx + Strings.tr.resx
# TSV tek doğruluk kaynağıdır; .resx dosyaları elle düzenlenmez. "\n" dizisi satır sonuna çevrilir.
param(
    [string]$Source = (Join-Path $PSScriptRoot '..\src\SsayCare.Localization\strings.tsv')
)

$ErrorActionPreference = 'Stop'
$target = Split-Path -Parent (Resolve-Path $Source)
$rows = Get-Content -LiteralPath $Source -Encoding UTF8 | Select-Object -Skip 1 | Where-Object { $_.Trim() -ne '' }

function Write-Resx([string]$path, [int]$column) {
    $settings = New-Object System.Xml.XmlWriterSettings
    $settings.Indent = $true
    $settings.Encoding = New-Object System.Text.UTF8Encoding($false)
    $writer = [System.Xml.XmlWriter]::Create($path, $settings)
    try {
        $writer.WriteStartElement('root')
        foreach ($header in @(
            @('resmimetype', 'text/microsoft-resx'),
            @('version', '2.0'),
            @('reader', 'System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089'),
            @('writer', 'System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089'))) {
            $writer.WriteStartElement('resheader')
            $writer.WriteAttributeString('name', $header[0])
            $writer.WriteElementString('value', $header[1])
            $writer.WriteEndElement()
        }

        $seen = @{}
        foreach ($row in $rows) {
            $parts = $row -split "`t"
            if ($parts.Count -ne 3) { throw "Expected 3 columns: $row" }
            if ($seen.ContainsKey($parts[0])) { throw "Duplicate key: $($parts[0])" }
            $seen[$parts[0]] = $true
            $writer.WriteStartElement('data')
            $writer.WriteAttributeString('name', $parts[0])
            $writer.WriteAttributeString('xml', 'space', $null, 'preserve')
            $writer.WriteElementString('value', $parts[$column].Replace('\n', "`n"))
            $writer.WriteEndElement()
        }

        $writer.WriteEndElement()
    }
    finally {
        $writer.Dispose()
    }
}

Write-Resx (Join-Path $target 'Strings.resx') 1
Write-Resx (Join-Path $target 'Strings.tr.resx') 2
Write-Host "Generated $($rows.Count) strings."

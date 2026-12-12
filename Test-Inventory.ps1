param([string]$ReleaseDirectory = "bin/Release/net10.0-windows")
$ErrorActionPreference="Stop"
$release=Join-Path $PSScriptRoot $ReleaseDirectory
$output=Join-Path ([IO.Path]::GetTempPath()) ("wapi-"+[guid]::NewGuid()+".json")
try {
    dotnet "$release\AudioInspector.dll" --snapshot $output
    if($LASTEXITCODE -ne 0){throw "Snapshot command failed"}
    $snapshot=Get-Content -Raw -LiteralPath $output | ConvertFrom-Json -AsHashtable
    if(!$snapshot.FinishedUtc -or !$snapshot.OS){throw "Missing collection metadata"}
    if(!$snapshot.Nodes.Count -and !$snapshot.Problems.Count){Write-Host "Inventory empty on this host"}
    foreach($edge in $snapshot.Edges){
        if(!$snapshot.Nodes.Contains($edge.From) -or !$snapshot.Nodes.Contains($edge.To)){throw "Dangling edge"}
    }
    foreach($node in $snapshot.Nodes.Values){
        if(!$node.Source -or !$node.Evidence){throw "Missing node evidence"}
    }
    Write-Host "Snapshot verified:" $snapshot.Nodes.Count "nodes," $snapshot.Edges.Count "edges," $snapshot.Problems.Count "findings"
} finally {if(Test-Path -LiteralPath $output){Remove-Item -LiteralPath $output}}


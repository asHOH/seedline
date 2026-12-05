param(
    [Parameter(Mandatory)][string]$InputFile,
    [Parameter(Mandatory)][string]$OutputFile
)
$ErrorActionPreference = 'Stop'
$inputDocument = [System.Text.Json.Nodes.JsonNode]::Parse([IO.File]::ReadAllText((Resolve-Path -LiteralPath $InputFile)))
$historyOptions = [System.Text.Json.JsonSerializerOptions]::new()
$historyOptions.WriteIndented = $true
$historyOptions.NewLine = "`r`n"
$historyOptions.Encoder = [System.Text.Encodings.Web.JavaScriptEncoder]::UnsafeRelaxedJsonEscaping
$compactHistoryOptions = [System.Text.Json.JsonSerializerOptions]::new($historyOptions)
$compactHistoryOptions.WriteIndented = $false
$checkpointOptions = [System.Text.Json.JsonSerializerOptions]::new()
function Get-SerializedBytes($Node, $Options) {
    [Text.Encoding]::UTF8.GetByteCount($Node.ToJsonString($Options))
}
$measurements = foreach ($case in $inputDocument['cases']) {
    $format = $case['format'].GetValue[string]()
    $options = if ($format -eq 'history') { $historyOptions } else { $checkpointOptions }
    $before = Get-SerializedBytes $case['base'] $options
    $after = Get-SerializedBytes $case['proposed'] $options
    $result = [ordered]@{
        name = $case['name'].GetValue[string]()
        format = $format
        variant = $case['variant'].GetValue[string]()
        before_bytes = $before
        after_bytes = $after
        added_bytes = $after - $before
        percent = [Math]::Round(100.0 * ($after - $before) / $before, 3)
    }
    if ($format -eq 'history') {
        $compactBefore = Get-SerializedBytes $case['base'] $compactHistoryOptions
        $compactAfter = Get-SerializedBytes $case['proposed'] $compactHistoryOptions
        $result['compact_before_bytes'] = $compactBefore
        $result['compact_after_bytes'] = $compactAfter
        $result['compact_added_bytes'] = $compactAfter - $compactBefore
        # Hypothetical homogeneous history workloads under vanilla's per-directory limits.
        $result['cloud_capacity_before'] = [Math]::Min(100, [Math]::Floor(5242880.0 / $before))
        $result['cloud_capacity_after'] = [Math]::Min(100, [Math]::Floor(5242880.0 / $after))
        $result['cloud_capacity_compact_after'] = [Math]::Min(100, [Math]::Floor(5242880.0 / $compactAfter))
    }
    foreach ($field in @('sample', 'sha256', 'facts', 'original_bytes')) {
        if ($null -ne $case[$field]) { $result[$field] = ConvertFrom-Json $case[$field].ToJsonString() }
    }
    if ($null -ne $case['original']) {
        $result['reserialized_original_bytes'] = Get-SerializedBytes $case['original'] $options
        $result['original_size_matches'] = $result.reserialized_original_bytes -eq $result.original_bytes
    }
    $result
}
$report = [ordered]@{
    method = ConvertFrom-Json $inputDocument['method'].ToJsonString()
    serializer = [ordered]@{
        runtime = [System.Environment]::Version.ToString()
        history = 'System.Text.Json, two-space indentation, CRLF, UnsafeRelaxedJsonEscaping'
        checkpoint = 'System.Text.Json, compact, default encoder (matching Utf8JsonWriter defaults)'
    }
    cloud_limits = [ordered]@{ bytes = 5242880; files = 100; scope = 'Each history directory; local files are retained' }
    measurements = @($measurements)
}
$report | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $OutputFile -Encoding utf8

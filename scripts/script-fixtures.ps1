# Each test owns one fresh directory. Only a successful test reaches Remove-ScriptFixture.
function New-ScriptFixture([ValidatePattern('^[a-z]+(-[a-z]+)*$')][string]$Suite) {
    $cache = Join-Path (Split-Path -Parent $PSScriptRoot) '.cache'
    $parent = Join-Path $cache "$Suite-tests"
    foreach ($path in $cache, $parent) {
        $directory = New-Item -ItemType Directory -Path $path -Force
        if ($directory.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked fixture directory: $path" }
    }
    $path = Join-Path $parent ([guid]::NewGuid().ToString())
    $script:ownedFixturePath = (New-Item -ItemType Directory -Path $path).FullName
    $script:ownedFixturePath
}

function Remove-ScriptFixture([string]$Directory) {
    $root = Get-Item -LiteralPath $Directory -Force
    $cache = Join-Path (Split-Path -Parent $PSScriptRoot) '.cache'
    if (!$root.PSIsContainer -or $root.FullName -cne $script:ownedFixturePath -or $root.Parent.Parent.FullName -ne $cache) {
        throw "Not this test's fixture: $Directory"
    }
    # The copy checks use hard-linked files. Refuse redirects, including nested junctions.
    foreach ($directoryInfo in $root.Parent.Parent, $root.Parent, $root) {
        if ($directoryInfo.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked fixture directory: $directoryInfo" }
    }
    if (Get-ChildItem -LiteralPath $root.FullName -Recurse -Force -Attributes ReparsePoint) {
        throw "Linked entry in fixture: $Directory"
    }
    Remove-Item -LiteralPath $root.FullName -Recurse -Force
}

# Fetch only from the public upstream. Never reset a checkout with local changes.
$ErrorActionPreference = 'Stop'
$root = Join-Path $PSScriptRoot '.vrf'
$revision = '409ee63ebdd364fea86196848da03e6e882dd274'
if (-not (Test-Path -LiteralPath $root)) {
    git init -q $root
    if ($LASTEXITCODE) { throw "Failed to initialize $root" }
    git -C $root fetch --depth=1 https://github.com/ValveResourceFormat/ValveResourceFormat.git $revision
    if ($LASTEXITCODE) { throw 'Failed to download ValveResourceFormat' }
    git -C $root checkout --detach $revision
    if ($LASTEXITCODE) { throw 'Failed to check out the pinned revision' }
}
if ((git -C $root rev-parse HEAD) -ne $revision) {
    throw 'Unexpected .vrf revision. Move the existing checkout aside before retrying.'
}
foreach ($name in 'vrf.patch', 'viewmodel.patch') {
    $patch = Join-Path $PSScriptRoot $name
    git -C $root apply --reverse --check --quiet $patch
    if ($LASTEXITCODE) {
        git -C $root apply $patch
        if ($LASTEXITCODE) { throw "Could not apply $name" }
    }
}
Write-Host "ValveResourceFormat $revision is ready."

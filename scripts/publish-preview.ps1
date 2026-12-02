param([Parameter(Mandatory)][string]$Directory, [switch]$Publish, [switch]$NotesOnly)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$repository = 'BuanDesu/Borderless-Canvas'
$repositoryId = 1435936136
$package = [IO.Path]::GetFullPath($Directory)
$archive = "$package.zip"
if ($NotesOnly -and $Publish) { throw 'Choose either local notes or publication.' }
$verified = & (Join-Path $PSScriptRoot 'verify-trial.ps1') -Directory $package -Archive $archive -RequireClean:(!$NotesOnly) -RejectLocalBuildPaths
$sourceRevision = $verified.Source
$version = $verified.Version
if ($version -notmatch '^\d+\.\d+\.\d+-[0-9A-Za-z.-]+$') { throw 'This entry point publishes prereleases only.' }
$tag = "v$version"
$digest = $verified.ArchiveSha256.ToLowerInvariant()

function Read-VersionChanges([string]$Changelog, [string]$Version) {
    $heading = '(?m)^##[ \t]+' + [regex]::Escape($Version) + '[ \t]*\r?$'
    $sections = [regex]::Matches($Changelog, $heading)
    if ($sections.Count -ne 1) { throw 'The version must have one matching changelog section.' }
    $section = $sections[0]
    $remainder = $Changelog.Substring($section.Index + $section.Length)
    $next = [regex]::Match($remainder, '(?m)^##[ \t]+')
    $changes = if ($next.Success) { $remainder.Substring(0, $next.Index).Trim() } else { $remainder.Trim() }
    if (!$changes) { throw 'The changelog section has no release notes.' }
    return $changes
}

function Format-PreviewNotes([string]$Changes, [string]$Evidence) {
    return @"
Windows x64 便携试用版 **$version**。完整解压 ZIP 后运行 Start.cmd。包内含运行环境和独立恢复工具 Recover.cmd。

$Changes

来源提交：$sourceRevision
SHA-256：$digest

$Evidence
"@
}

if ($NotesOnly) {
    $changes = Read-VersionChanges (Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $taskRoot 'CHANGELOG.md')) $version
    $build = if ($verified.Clean) { '清洁来源' } else { '工作树试用构建' }
    Format-PreviewNotes $changes "本地说明预览（$build）。发布证据以验收清单为准。"
    return
}

if (!$verified.SelfContained -or !$verified.ReleaseChecksRun) {
    throw 'Publish only a fully checked portable preview.'
}
$receipt = Join-Path $taskRoot ".local/release-publish/$tag"
New-Item -ItemType Directory -Path $receipt -Force | Out-Null
function Read-GitHub([string]$Endpoint) {
    for ($attempt = 0; $attempt -lt 4; $attempt++) {
        $json = gh api "repos/$repository/$Endpoint" 2> (Join-Path $receipt 'read-error.log')
        if ($LASTEXITCODE -eq 0) { return ($json -join "`n" | ConvertFrom-Json) }
        Start-Sleep -Milliseconds 500
    }
    throw 'GitHub read failed; mutations are not automatically retried.'
}
function Read-Repository {
    $json = gh api "repos/$repository" 2> (Join-Path $receipt 'repository-error.log')
    if ($LASTEXITCODE -ne 0) { throw 'Cannot verify the publishing repository.' }
    $repo = $json -join "`n" | ConvertFrom-Json
    if ($repo.id -ne $repositoryId -or $repo.full_name -ne $repository -or $repo.private -or $repo.default_branch -ne 'main') { throw 'Publishing repository identity, visibility or default branch differs.' }
    return $repo
}
function Git-Command([string[]]$Arguments) {
    $result = git @Arguments
    if ($LASTEXITCODE -ne 0) { throw 'Git operation failed; inspect state before retrying.' }
    return ($result -join "`n").Trim()
}
function Read-Release {
    $items = @(Read-GitHub 'releases?per_page=100' | Where-Object tag_name -EQ $tag)
    if ($items.Count -gt 1) { throw 'Multiple releases share this tag.' }
    if ($items.Count) { return $items[0] }
    return $null
}
function Assert-ReleaseIdentity($Release) {
    if (!$Release -or !$Release.prerelease -or $Release.tag_name -cne $tag) {
        throw 'Release must be a prerelease for the expected tag.'
    }
    $sourceLines = [regex]::Matches([string]$Release.body, '(?m)^来源提交：[ \t]*([^\r\n]+?)[ \t]*\r?$')
    $hashLines = [regex]::Matches([string]$Release.body, '(?m)^SHA-256：[ \t]*([^\r\n]+?)[ \t]*\r?$')
    if ($sourceLines.Count -ne 1 -or $sourceLines[0].Groups[1].Value -ne $sourceRevision -or
        $hashLines.Count -ne 1 -or $hashLines[0].Groups[1].Value -ne $digest) {
        throw 'Release notes must identify the verified source and ZIP SHA-256.'
    }
}
Push-Location $taskRoot
try {
    Read-Repository | Out-Null
    $head = Git-Command @('rev-parse','HEAD')
    if ($head -ne $sourceRevision -or (Git-Command @('status','--porcelain','--untracked-files=no'))) { throw 'The package must match clean current source.' }
    if (([xml](Get-Content -Raw -LiteralPath Version.props)).Project.PropertyGroup.Version -ne $version) { throw 'Version.props differs from the package.' }
    if ((Read-GitHub 'branches/main').commit.sha -ne $head) { throw 'Remote main differs from the package source.' }
    $runs = @((Read-GitHub "actions/runs?head_sha=$head&per_page=100").workflow_runs)
    if (!$runs.Count -or @($runs | Where-Object { $_.head_sha -ne $head -or $_.status -ne 'completed' -or $_.conclusion -ne 'success' }).Count) { throw 'Exact source CI must have completed successfully.' }
    $jobs = @((Read-GitHub "actions/runs/$($runs[0].id)/jobs?per_page=100").jobs)
    foreach ($name in @('check','Hidden UI and scene checks')) {
        if (!@($jobs | Where-Object { $_.name -eq $name -and $_.conclusion -eq 'success' }).Count) { throw 'A required exact-source CI job is missing.' }
    }
    & (Join-Path $PSScriptRoot 'check-repository-privacy.ps1') -SourceRevision $head
    $email = Git-Command @('config','--local','user.email')
    if ($email -notmatch '^[^\s<>@]+@users\.noreply\.github\.com$') { throw 'Tag identity must use GitHub noreply; value withheld.' }
    $remoteTag = Git-Command @('ls-remote','origin',"refs/tags/$tag^{}")
    if (!$remoteTag) {
        git show-ref --verify --quiet "refs/tags/$tag"
        if ($LASTEXITCODE -ne 1) { throw 'Local tag already exists; inspect before publishing.' }
        $priorName = $env:GIT_COMMITTER_NAME; $priorEmail = $env:GIT_COMMITTER_EMAIL
        try {
            $env:GIT_COMMITTER_NAME = 'BuanDesu'; $env:GIT_COMMITTER_EMAIL = $email
            Git-Command @('-c','tag.gpgSign=false','tag','-a',$tag,$head,'-m',"Windows x64 portable preview $version") | Out-Null
        } finally { $env:GIT_COMMITTER_NAME = $priorName; $env:GIT_COMMITTER_EMAIL = $priorEmail }
        Git-Command @('push','origin',"refs/tags/$tag") | Out-Null
    }
    if ((Git-Command @('ls-remote','origin',"refs/tags/$tag^{}")).Split()[0] -ne $head) { throw 'The release tag differs from the checked source.' }
    $tagger = (Git-Command @('for-each-ref','--format=%(taggeremail)',"refs/tags/$tag")).Trim([char[]]'<>')
    if ($tagger -notmatch '^[^\s<>@]+@users\.noreply\.github\.com$') { throw 'Tag metadata must use noreply; value withheld.' }
    $digest = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    $upload = Join-Path $receipt "BorderlessCanvas-$version-win-x64-portable.zip"
    if (Test-Path -LiteralPath $upload) {
        if ((Get-FileHash -LiteralPath $upload -Algorithm SHA256).Hash.ToLowerInvariant() -ne $digest) { throw 'Existing staged upload differs; do not overwrite.' }
    } else { Copy-Item -LiteralPath $archive -Destination $upload }
    $checksum = "$upload.sha256"
    [IO.File]::WriteAllText($checksum, "$digest  $([IO.Path]::GetFileName($upload))`n", [Text.Encoding]::ASCII)
    $changes = Read-VersionChanges (Git-Command @('show', "${head}:CHANGELOG.md")) $version
    $notes = Format-PreviewNotes $changes '已核验对应提交的 CI、便携包及原生检查。物理设备与第三方窗口的完整运行效果仍需人工验收。'
    $notesPath = Join-Path $receipt 'notes.md'
    [IO.File]::WriteAllText($notesPath, $notes, [Text.Encoding]::UTF8)
    $release = Read-Release
    if (!$release) {
        Read-Repository | Out-Null
        gh release create $tag --repo $repository --verify-tag --draft --prerelease --title "Borderless Canvas $version · Windows x64 portable" --notes-file $notesPath *> (Join-Path $receipt 'create.log')
        if ($LASTEXITCODE -ne 0) { throw 'Draft creation failed; inspect state before retrying.' }
        $release = Read-Release
    }
    Assert-ReleaseIdentity $release
    $paths = @($upload,$checksum)
    $expected = @($paths | ForEach-Object { [IO.Path]::GetFileName($_) })
    if (@($release.assets | Where-Object { $_.name -notin $expected }).Count) { throw 'Unexpected release assets; do not overwrite.' }
    $missing = @($paths | Where-Object { [IO.Path]::GetFileName($_) -notin @($release.assets.name) })
    if ($missing.Count) {
        gh release upload $tag @missing --repo $repository *> (Join-Path $receipt 'upload.log')
        if ($LASTEXITCODE -ne 0) { throw 'Asset upload failed; inspect current assets before retrying.' }
    }
    $release = Read-Release
    if ($release.assets.Count -ne 2) { throw 'The portable archive and checksum must both be present.' }
    foreach ($path in $paths) {
        $asset = @($release.assets | Where-Object name -EQ ([IO.Path]::GetFileName($path)))
        if ($asset.Count -ne 1 -or $asset[0].size -ne (Get-Item -LiteralPath $path).Length) { throw 'Remote asset name/length differs.' }
        $localDigest = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($asset[0].digest -and $asset[0].digest -ne "sha256:$localDigest") { throw 'Remote asset digest differs.' }
    }
    if ($Publish -and $release.draft) {
        Read-Repository | Out-Null
        gh release edit $tag --repo $repository --draft=false --prerelease *> (Join-Path $receipt 'publish.log')
        if ($LASTEXITCODE -ne 0) { throw 'Publishing failed; inspect state before retrying.' }
    }
    $release = Read-Release
    if ($Publish -and ($release.draft -or !$release.prerelease)) { throw 'Public prerelease state was not verified.' }
    [ordered]@{ RepositoryId=$repositoryId; Version=$version; SourceRevision=$head; ReleaseId=$release.id; Tag=$tag; Draft=$release.draft; Prerelease=$release.prerelease; ArchiveSha256=$digest; AssetNames=@($release.assets.name) } |
        ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $receipt 'receipt.json')
    Write-Output "PASS Checked portable prerelease $tag; archive/checksum metadata verified."
} finally { Pop-Location }

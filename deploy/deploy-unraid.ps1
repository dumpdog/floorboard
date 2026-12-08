<#
 Build the Floorboard image on an Unraid server and (re)start the Floorboard container.
 Touches ONLY: image floorboard, container Floorboard, <AppData> (build/ is rewritten; secrets/ and config are never touched)
 and the template /boot/config/plugins/dockerMan/templates-user/my-Floorboard.xml (backed up first).
 Usage:  powershell -File deploy\deploy-unraid.ps1 -Ssh root@unraid.local -Url http://unraid.local:8095 [-Tz Europe/London] [-AppData /mnt/user/appdata/floorboard] [-SkipTests]
#>
param(
  [Parameter(Mandatory = $true)][string]$Ssh,
  [Parameter(Mandatory = $true)][string]$Url,
  [string]$Tz  = 'UTC',
  [string]$AppData = '/mnt/user/appdata/floorboard',
  [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
$root   = Split-Path -Parent $PSScriptRoot            # repository root
$remote = $AppData
$bsdtar = Join-Path $env:SystemRoot 'System32\tar.exe'   # Windows tar, not a Git-Bash GNU tar earlier in PATH
$tar    = Join-Path $env:TEMP 'floorboard-build.tar.gz'

function Run($what, [scriptblock]$cmd) {
  Write-Host "== $what"
  & $cmd
  if ($LASTEXITCODE -ne 0) { throw "$what failed (exit $LASTEXITCODE)" }
}

if (-not $SkipTests) {
  Push-Location $root
  try { Run 'host tests' { dotnet test Floorboard.sln -c Release } } finally { Pop-Location }
  Push-Location (Join-Path $root 'panel')
  try { Run 'panel tests' { npx vitest run } } finally { Pop-Location }
}

# 1. build context: an allow-list (never the secrets folder), see also .dockerignore
Push-Location $root
try {
  if (Test-Path $tar) { Remove-Item $tar -Force }
  $paths = @('Dockerfile', '.dockerignore', 'panel', 'src', 'samples/floorplans')
  $excl  = @('node_modules', 'dist', 'screenshots', 'bin', 'obj', 'secrets', '*.token', 'plex-token*') | ForEach-Object { "--exclude=$_" }
  Run 'pack build context' { & $bsdtar -czf $tar @excl @paths }
  $names = & $bsdtar -tzf $tar
  $bad = $names | Where-Object { $_ -match '(^|/)secrets/|crestron\.json|plex-token|ha-token|\.token$' }
  if ($bad) { throw "refusing to ship: the build context contains secret-looking paths: $($bad -join ', ')" }
  Write-Host ("   {0} files, {1:N1} MB" -f $names.Count, ((Get-Item $tar).Length / 1MB))
} finally { Pop-Location }

# 2. copy and build on the server
Run 'prepare build folder' { ssh $Ssh "mkdir -p $remote/build && rm -rf $remote/build/* && mkdir -p $remote/secrets $remote/floorplans" }
Run 'copy context'         { scp $tar "${Ssh}:$remote/build/context.tar.gz" }
Run 'unpack'               { ssh $Ssh "cd $remote/build && tar xzf context.tar.gz && rm context.tar.gz" }
Run 'docker build'         { ssh $Ssh "cd $remote/build && docker build -t floorboard:latest ." }

# 3. replace the container (only this name)
Run 'replace container' { ssh $Ssh "docker rm -f Floorboard >/dev/null 2>&1; docker run -d --name Floorboard --restart unless-stopped -p 8095:8095 -e TZ=$Tz -v ${remote}:/data floorboard:latest" }

# 4. Unraid template (so the container shows in the Docker tab)
$tpl = Join-Path $PSScriptRoot 'unraid\my-Floorboard.xml'
$dst = '/boot/config/plugins/dockerMan/templates-user/my-Floorboard.xml'
$day = Get-Date -Format 'yyyyMMdd'
Run 'template backup' { ssh $Ssh "if [ -f $dst ]; then cp $dst $dst.bak-$day; fi" }
Run 'template copy'   { scp $tpl "${Ssh}:$dst" }

# 5. wait for health, print status
Write-Host "== waiting for $Url/healthz"
$ok = $false
for ($i = 0; $i -lt 40 -and -not $ok; $i++) {
  try { $ok = ((Invoke-WebRequest "$Url/healthz" -UseBasicParsing -TimeoutSec 3).Content.Trim() -eq 'ok') } catch { Start-Sleep -Seconds 2 }
}
if (-not $ok) { ssh $Ssh 'docker logs --tail 40 Floorboard'; throw 'Floorboard did not become healthy' }
Write-Host 'healthz: ok'
(Invoke-WebRequest "$Url/status" -UseBasicParsing).Content

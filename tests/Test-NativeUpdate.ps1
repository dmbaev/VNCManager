param([string]$ReleaseDirectory = (Join-Path $PSScriptRoot '..\artifacts\VNCManager'))
$ErrorActionPreference='Stop'
$root=Join-Path ([IO.Path]::GetTempPath()) ('VncTray-native-test-'+[Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($root)
$owned=[Collections.Generic.List[int]]::new()
function Assert([bool]$condition,[string]$message){if(!$condition){throw $message}; Write-Output "PASS: $message"}
try {
    $vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $vs=& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    foreach($kind in @(0,1,2)) {
        & (Join-Path $PSScriptRoot 'NativeUpdateProbe\build.cmd') $vs.Trim() $root $kind
        if($LASTEXITCODE -ne 0){throw 'Probe compilation failed'}
    }
    foreach($kind in @(1,2)) {
        $install=Join-Path $root "case-$kind"
        [void][IO.Directory]::CreateDirectory((Join-Path $install 'app'))
        Copy-Item -LiteralPath (Join-Path $ReleaseDirectory 'VNC Manager.exe') -Destination $install
        Copy-Item -LiteralPath (Join-Path $root 'probe-0.exe') -Destination (Join-Path $install 'app\VncTray.exe')
        $oldHash=(Get-FileHash -LiteralPath (Join-Path $install 'app\VncTray.exe')).Hash
        $stageName='.update-'+[Guid]::NewGuid().ToString('N')
        $stage=Join-Path $install $stageName
        [void][IO.Directory]::CreateDirectory((Join-Path $stage 'app'))
        Copy-Item -LiteralPath (Join-Path $root "probe-$kind.exe") -Destination (Join-Path $stage 'app\VncTray.exe')
        $old=Start-Process -FilePath (Join-Path $install 'app\VncTray.exe') -ArgumentList '--parent' -WindowStyle Hidden -PassThru
        $owned.Add($old.Id)
        # Match the managed application: the helper starts with app as its inherited
        # working directory and must switch to the installation root before swapping it.
        $helper=Start-Process -FilePath (Join-Path $install 'VNC Manager.exe') -WorkingDirectory (Join-Path $install 'app') -ArgumentList @('--apply-update',$stageName,$old.Id,[Guid]::NewGuid().ToString('N')) -WindowStyle Hidden -PassThru
        $owned.Add($helper.Id)
        $watch=[Diagnostics.Stopwatch]::StartNew()
        while(!(Test-Path -LiteralPath (Join-Path $stage 'helper.ready'))) {
            if($helper.HasExited -or $watch.Elapsed.TotalSeconds -gt 10){throw 'Updater readiness failed'}
            Start-Sleep -Milliseconds 100
        }
        Assert (!$helper.HasExited -and !$old.HasExited) 'updater waits for old application before replacing files'
        [IO.File]::WriteAllText((Join-Path $install "stop-$($old.Id)"),'stop')
        Assert ($old.WaitForExit(5000)) 'old application closed cleanly'
        Assert ($helper.WaitForExit(15000)) 'updater transaction finished'
        $reportWatch=[Diagnostics.Stopwatch]::StartNew()
        while(!(Test-Path -LiteralPath (Join-Path $install 'probe-started.txt'))) {
            if($reportWatch.Elapsed.TotalSeconds -gt 5){throw 'Restarted application did not report its PID'}
            Start-Sleep -Milliseconds 100
        }
        $report=(Get-Content -LiteralPath (Join-Path $install 'probe-started.txt') -Raw).Trim().Split(' ')
        $newPid=[int]$report[1]; $owned.Add($newPid)
        if($kind -eq 1) {
            Assert ($helper.ExitCode -eq 0 -and $report[0] -eq '1') 'new version started and acknowledged readiness'
            Assert (!(Test-Path -LiteralPath (Join-Path $install '.app-previous'))) 'successful update cleaned backup'
        } else {
            Assert ($helper.ExitCode -ne 0 -and $report[0] -eq '0') 'failed startup automatically restarts previous version'
            Assert ((Get-FileHash -LiteralPath (Join-Path $install 'app\VncTray.exe')).Hash -eq $oldHash) 'rollback restores original executable byte for byte'
        }
        Assert (!(Test-Path -LiteralPath (Join-Path $install '.update-pending'))) 'transaction marker cleared'
        [IO.File]::WriteAllText((Join-Path $install "stop-$newPid"),'stop')
        $new=Get-Process -Id $newPid -ErrorAction SilentlyContinue
        if($new){Assert ($new.WaitForExit(5000)) 'test application stopped'}
    }
    Write-Output 'All native update scenarios passed.'
} catch { Write-Output "FAIL: $_"; throw }
finally {
    foreach($id in $owned) {
        $process=Get-Process -Id $id -ErrorAction SilentlyContinue
        if($process -and $process.Path -and $process.Path.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)){
            Stop-Process -Id $id -ErrorAction SilentlyContinue
            [void]$process.WaitForExit(5000)
        }
    }
    foreach($process in @(Get-Process VncTray -ErrorAction SilentlyContinue)) {
        if($process.Path -and $process.Path.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)){
            Stop-Process -Id $process.Id -ErrorAction SilentlyContinue
            [void]$process.WaitForExit(5000)
        }
    }
    $absolute=[IO.Path]::GetFullPath($root)
    if([IO.Path]::GetDirectoryName($absolute) -ne [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') -or
        [IO.Path]::GetFileName($absolute) -notmatch '^VncTray-native-test-[a-f0-9]{32}$'){throw 'Unexpected test cleanup path'}
    Remove-Item -LiteralPath $absolute -Recurse -Force
}

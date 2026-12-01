param([Parameter(Mandatory)][string]$HostDir,[Parameter(Mandatory)][string]$Recipe,
      [Parameter(Mandatory)][string]$Build,[ValidateSet('play','verify')][string]$Mode)
$ErrorActionPreference='Stop'
$run=Split-Path -Parent $Recipe
$log=Join-Path $run 'player.log'
$exe=Join-Path $HostDir 'Player/AI-RTS-Spectator.exe'
$launch=@('--observation-ci','--plaster-factory','--plaster-flat','--glass-pane','--plaster-curve',
    '--material-suite','--material-start','gap','--material-build',$Build,'--generated-wall',$Recipe,
    '-screen-fullscreen','0','-screen-width','1120','-screen-height','740','-force-d3d11','-logFile',$log)
$proof=$Mode -eq 'verify'
if($proof){$launch+=@('--wall-measure',$run)}
$quoted=@($launch | ForEach-Object {if($_ -match '\s'){'"'+$_+'"'}else{$_}})
$dir=Get-Item -LiteralPath $HostDir
while($dir -and !(Test-Path "$($dir.FullName)/clients/unity/Open-Preview.ps1")){$dir=$dir.Parent}
if($dir){
    $p=& "$($dir.FullName)/clients/unity/Open-Preview.ps1" -Player $exe -PlayerArguments $quoted -IsolatedCapture:$proof
}else{
    $window=if($proof){'Hidden'}else{'Normal'}
    $p=Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -ArgumentList $quoted -WindowStyle $window -PassThru
}
if($proof){
    if(!$p.WaitForExit(150000)){$p.Kill();throw "Unity verification timed out. $log"}
    if($p.ExitCode -ne 0 -or !(Test-Path "$run/witness.json")){throw "Unity verification failed. $log"}
}else{
    $until=(Get-Date).AddSeconds(60)
    do{
        if($p.HasExited){throw "Unity exited during wall installation. $log"}
        if((Test-Path $log) -and (Select-String -LiteralPath $log -SimpleMatch 'WALL_GENERATOR_READY' -Quiet)){return}
        Start-Sleep -Milliseconds 250
    }while((Get-Date) -lt $until)
    throw "Wall did not report ready. $log"
}

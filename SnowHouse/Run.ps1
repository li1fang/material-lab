param([Parameter(Mandatory)][string]$Build,
      [ValidateSet('original','shifted')][string]$Case='original',
      [string]$Evidence,[switch]$Film,[switch]$CheckSky,[string]$CaptureLauncher)
$ErrorActionPreference='Stop'
$dir=(Resolve-Path -LiteralPath $Build).Path
$player=Join-Path $dir 'Player/AI-RTS-Spectator.exe'
$cad=Join-Path $dir $(if($Case -eq 'shifted'){'CAD/shifted.json'}else{'CAD/facade.json'})
$arguments=@('--observation-ci','--playground-houses',"$dir/CAD/site.json",'--house-snow',"$dir/Player/weather",
    '--snow-cad',$cad,'--facade-finish','plaster','-screen-fullscreen','0','-screen-width','1280','-screen-height','800','-force-d3d11')
if($Evidence){
    if(Test-Path -LiteralPath $Evidence){throw "Choose a new evidence directory: $Evidence"}
    $out=(New-Item -ItemType Directory -Path $Evidence).FullName
    $arguments+=@('--house-output',$out,'-logFile',"$out/player.log")
}elseif($Film -or $CheckSky){throw 'Film and CheckSky require Evidence'}
if($Film){$arguments+='--snow-film'}
if($CheckSky){$arguments+='--check-house-sky'}
$quoted=@($arguments | ForEach-Object {if($_ -match '\s'){'"'+$_+'"'}else{$_}})
if($CaptureLauncher){
    $p=& $CaptureLauncher -Player $player -PlayerArguments $quoted -IsolatedCapture:([bool]$Evidence)
}else{
    $p=Start-Process -FilePath $player -WorkingDirectory "$dir/Player" -ArgumentList $quoted -PassThru
}
if($Evidence){
    if(!$p.WaitForExit(240000)){$p.Kill(); throw "Timed out. See $out/player.log"}
    if($p.ExitCode -ne 0 -or !(Test-Path "$out/house-snow.json") -or !(Get-Content "$out/house-snow.json" -Raw|ConvertFrom-Json).passed){
        throw "Acceptance failed. See $out/player.log"
    }
}

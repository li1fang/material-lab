param([ValidateSet('factory','pair','lighthouse')][string]$Scene='factory',
      [string]$Recipe,[string]$ProofOutput)
$ErrorActionPreference='Stop'
$metadata=Get-Content -LiteralPath "$PSScriptRoot/kit.json" -Raw -Encoding UTF8|ConvertFrom-Json
$player="$PSScriptRoot/Player/AI-RTS-Spectator.exe"
if((Get-FileHash -LiteralPath "$PSScriptRoot/Player/Managed/Assembly-CSharp.dll").Hash -ne $metadata.assembly){
    throw 'Material runtime differs from this kit'
}
$arguments=@('--observation-ci','--material-build',$metadata.build,'-screen-fullscreen','0','-screen-width','1120','-screen-height','740','-force-d3d11')
switch($Scene){
    'factory' {
        if(!$Recipe){$Recipe="$PSScriptRoot/wall-pair.json"}
        $arguments+=@('--plaster-factory','--plaster-flat','--glass-pane','--plaster-curve','--material-suite','--material-start','gap',
            '--layer-recipe',(Resolve-Path -LiteralPath $Recipe).Path)
    }
    'pair' {
        if(!$Recipe){$Recipe="$PSScriptRoot/wall-pair.json"}
        $arguments+=@('--layer-contact','--layer-start-gap','--layer-recipe',(Resolve-Path -LiteralPath $Recipe).Path,
            '--layer-takes',"$PSScriptRoot/Takes")
    }
    'lighthouse' {$arguments+='--lighthouse'}
}
if($ProofOutput){
    $proof=(New-Item -ItemType Directory -Path $ProofOutput -ErrorAction Stop).FullName
    if($Scene -eq 'pair'){$arguments+=@('--kit-measure',$proof)}
    else{$arguments+=@('--house-output',$proof);if($Scene -eq 'factory'){$arguments+=@('--material-proof','material-suite')}}
    $log="$proof/player.log"
}else{
    $logs=New-Item -ItemType Directory "$PSScriptRoot/logs" -Force
    $log=Join-Path $logs.FullName "$(Get-Date -Format yyyyMMdd-HHmmss-fff).log"
}
$arguments+=@('-logFile',$log)
$folder=Get-Item -LiteralPath $PSScriptRoot
while($folder -and !(Test-Path -LiteralPath "$($folder.FullName)/clients/unity/Open-Preview.ps1")){$folder=$folder.Parent}
if($folder){
    $preview="$($folder.FullName)/clients/unity/Open-Preview.ps1"
    $deadline=(Get-Date).AddMinutes(6)
    while($true){
        try{$proc=& $preview -Player $player -PlayerArguments $arguments -IsolatedCapture:([bool]$ProofOutput);break}
        catch{if(!$ProofOutput -or $_.Exception.Message -notlike '*Another AI RTS isolated capture*' -or (Get-Date) -gt $deadline){throw};Start-Sleep -Seconds 2}
    }
}else{
    if(@(Get-Process -Name AI-RTS-Spectator -ErrorAction SilentlyContinue).Count){throw 'Close the current AI RTS player before launching this kit.'}
    $quoted=$arguments|ForEach-Object {if($_ -match '"'){throw 'Unexpected quote in argument'};'"'+$_+'"'}
    $proc=Start-Process -FilePath $player -WorkingDirectory (Split-Path $player) -ArgumentList $quoted -PassThru
}
if($ProofOutput){
    if(!$proc.WaitForExit(180000)){$proc.Kill();throw "Player timed out: $log"}
    if($proc.ExitCode -ne 0 -or !(Test-Path "$proof/witness.json") -or !(Get-Content "$proof/witness.json" -Raw -Encoding UTF8|ConvertFrom-Json).passed){throw "Packaged player failed: $log"}
}
Write-Output "$($metadata.build) | $Scene | PID $($proc.Id) | $log"

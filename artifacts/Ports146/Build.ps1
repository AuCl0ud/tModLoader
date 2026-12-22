param([string[]]$Names=@('SerousCommonLib','MagicStorage','SilkyUIFramework','ImproveGame','AlchemistNPCLite','RecipeBrowser'))
$ErrorActionPreference='Stop'
$test=$PSScriptRoot
$ms="$test\ModSources"
$dev=[IO.Path]::GetFullPath("$test\..\tModLoaderDev")
if(!(Test-Path "$dev\tModLoader.dll")){throw "Missing $dev\tModLoader.dll"}
New-Item -ItemType Directory -Force "$test\Mods","$test\Workshop" | Out-Null
if(!(Test-Path "$ms\tModLoader.targets")){
    '<Project><Import Project="../../tModLoaderDev/tMLMod.targets" /></Project>' | Set-Content -Encoding utf8 "$ms\tModLoader.targets"
}
Push-Location $dev
try {
    foreach($name in $Names){
        $log="$test/$name.log"
        if(Test-Path "$ms/$name/$name.csproj"){
            if ($name -in 'SilkyUIFramework','ImproveGame') {
                foreach ($project in @('SilkyUIFramework',$name) | Select-Object -Unique) {
                    New-Item -ItemType Directory -Path "$ms/$project/obj" -Force | Out-Null
                    @{ModDirectory="$test\Mods\";TmlVersion=2;BuildIdentifier=(Get-Item "$dev/tModLoader.dll").VersionInfo.ProductVersion} | ConvertTo-Json -Compress | Set-Content -Encoding utf8 "$ms/$project/obj/BuildConfig.json"
                }
            }
            dotnet build "$ms/$name/$name.csproj" -c Release -p:NuGetAudit=false "-p:ModDirectory=$test/Mods/" -clp:ErrorsOnly *> $log
        }else{
            dotnet tModLoader.dll -server -tmlsavedirectory "$test" -steamworkshopfolder "$test\Workshop" -build "$ms\$name" *> $log
        }
        if($LASTEXITCODE -or !(Test-Path "$test/Mods/$name.tmod")){
            Get-Content $log -First 15
            throw "Build failed for $name"
        }
        Write-Output "$test\Mods\$name.tmod"
    }
    $active = Get-Content "$test/Mods/enabled.json" -Raw | ConvertFrom-Json
    ConvertTo-Json -InputObject @($active | Where-Object {$_} | Select-Object -Unique) | Set-Content "$test/Mods/enabled.json"
}finally{Pop-Location}

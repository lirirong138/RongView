$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$source=Get-Content -LiteralPath (Join-Path $root 'src\RongView\Services\DeletedImageStore.cs') -Raw
Add-Type -TypeDefinition ($source + @'
public static class RecoveryProbe {
    public static void Run(string folder) {
        var r = new RongView.DeletedImageRecord { OriginalIndex=0, OriginalPath=System.IO.Path.Combine(folder,"original.png"), TempPath=System.IO.Path.Combine(folder,"pending.png") };
        RongView.DeletedImageStore.Persist(r);
        if(RongView.DeletedImageStore.LoadLatest(folder)!=null) throw new System.Exception("Recovered nonexistent image");
        System.IO.File.WriteAllText(r.TempPath,"retained image");
        System.IO.File.WriteAllText(System.IO.Path.Combine(folder,"bad.pending"),"bad journal");
        var loaded=RongView.DeletedImageStore.LoadLatest(folder);
        if(loaded==null || loaded.OriginalPath!=r.OriginalPath || loaded.TempPath!=r.TempPath) throw new System.Exception("Restart recovery failed");
        RongView.DeletedImageStore.Forget(loaded);
        if(RongView.DeletedImageStore.LoadLatest(folder)!=null || !System.IO.File.Exists(r.TempPath)) throw new System.Exception("Forget damaged image");
    }
}
'@)
$folder=Join-Path $env:TEMP ('RongView-Recovery-Test-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $folder | Out-Null
try { [RecoveryProbe]::Run($folder); Write-Output 'DELETED_IMAGE_RECOVERY=PASS' }
finally {
    $resolved=[IO.Path]::GetFullPath($folder)
    if ($resolved.StartsWith([IO.Path]::GetFullPath($env:TEMP).TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase) -and (Split-Path -Leaf $resolved).StartsWith('RongView-Recovery-Test-')) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}

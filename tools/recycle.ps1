param([Parameter(Mandatory=$true)][string[]]$Paths)
Add-Type -AssemblyName Microsoft.VisualBasic
$ok = 0; $fail = 0
foreach ($p in $Paths) {
    if (Test-Path -LiteralPath $p -PathType Leaf) {
        try {
            [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($p, [Microsoft.VisualBasic.FileIO.UIOption]::OnlyErrorDialogs, [Microsoft.VisualBasic.FileIO.RecycleOption]::SendToRecycleBin)
            $ok++
        } catch {
            $fail++
            Write-Output "FAILED: $p -> $($_.Exception.Message)"
        }
    }
}
Write-Output "recycled=$ok failed=$fail"

# Sezryn PowerShell kernel: xanalar eyni sessiyada (dot-source), dəyişənlər qalır. Yalnız "işə sal" ilə başladılır.
[Console]::InputEncoding = New-Object System.Text.UTF8Encoding $false
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false
$ProgressPreference = 'SilentlyContinue'

function __SezrynEmit($kind, $text) {
    $message = @{ t = $kind }
    if ($null -ne $text) { $message.text = $text }
    [Console]::Out.WriteLine((ConvertTo-Json -Compress -InputObject $message))
    [Console]::Out.Flush()
}

function __SezrynFlush($batch) {
    if ($batch.Count -gt 0) {
        $text = ($batch | Out-String -Width 160).TrimEnd("`r", "`n")
        if ($text.Length -gt 0) { __SezrynEmit 'out' ($text + "`n") }
        $batch.Clear()
    }
}

__SezrynEmit 'ready' $PSVersionTable.PSVersion.ToString()
while ($null -ne ($__sezrynLine = [Console]::In.ReadLine())) {
    $__sezrynRequest = $__sezrynLine | ConvertFrom-Json
    $__sezrynBatch = New-Object System.Collections.ArrayList
    try {
        $__sezrynBlock = [scriptblock]::Create($__sezrynRequest.code)
        . $__sezrynBlock *>&1 | ForEach-Object {
            if ($_ -is [System.Management.Automation.ErrorRecord]) { __SezrynFlush $__sezrynBatch; __SezrynEmit 'err' (($_ | Out-String -Width 160).TrimEnd() + "`n") }
            elseif ($_ -is [System.Management.Automation.WarningRecord]) { __SezrynFlush $__sezrynBatch; __SezrynEmit 'err' ("XƏBƏRDARLIQ: " + $_.Message + "`n") }
            elseif ($_ -is [System.Management.Automation.InformationRecord]) { __SezrynFlush $__sezrynBatch; __SezrynEmit 'out' ([string]$_.MessageData + "`n") }
            elseif ($_ -is [System.Management.Automation.VerboseRecord] -or $_ -is [System.Management.Automation.DebugRecord]) { __SezrynFlush $__sezrynBatch; __SezrynEmit 'out' ($_.Message + "`n") }
            else { [void]$__sezrynBatch.Add($_) }
        }
        __SezrynFlush $__sezrynBatch
    }
    catch {
        __SezrynFlush $__sezrynBatch
        __SezrynEmit 'error' (($_ | Out-String -Width 160).Trim())
    }
    __SezrynEmit 'done'
}

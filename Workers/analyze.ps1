# Yalnız parse edir: istifadəçi skripti icra olunmur.
$ErrorActionPreference = 'Stop'
[Console]::InputEncoding = New-Object System.Text.UTF8Encoding $false
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false
$request = [Console]::In.ReadToEnd() | ConvertFrom-Json

if ($request.mode -eq 'commands') {
    # modulları import etmədən, yalnız siyahını oxuyur
    $names = Get-Command -CommandType Cmdlet, Function, Alias -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name -Unique
    [Console]::Out.Write((ConvertTo-Json -Compress -InputObject @($names)))
    return
}

$tokens = $null
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseInput([string]$request.text, [ref]$tokens, [ref]$errors)
$result = @{ errors = @(); commands = @(); functions = @(); assigned = @(); used = @() }

foreach ($e in $errors) {
    $result.errors += @{ start = $e.Extent.StartOffset; end = $e.Extent.EndOffset; message = $e.Message; id = $e.ErrorId }
}

$all = $ast.FindAll({ $true }, $true)
foreach ($node in $all) {
    if ($node -is [System.Management.Automation.Language.CommandAst]) {
        $first = $node.CommandElements[0]
        if ($first -is [System.Management.Automation.Language.StringConstantExpressionAst] -and $first.StringConstantType -eq 'BareWord') {
            $result.commands += @{ start = $first.Extent.StartOffset; length = $first.Extent.EndOffset - $first.Extent.StartOffset; name = $first.Value }
        }
    }
    elseif ($node -is [System.Management.Automation.Language.FunctionDefinitionAst]) {
        $result.functions += $node.Name
    }
    elseif ($node -is [System.Management.Automation.Language.VariableExpressionAst]) {
        $name = $node.VariablePath.UserPath
        $parent = $node.Parent
        while ($parent -is [System.Management.Automation.Language.ConvertExpressionAst] -or $parent -is [System.Management.Automation.Language.AttributedExpressionAst]) { $parent = $parent.Parent }
        $assigned = ($parent -is [System.Management.Automation.Language.AssignmentStatementAst] -and $parent.Left.Extent.StartOffset -le $node.Extent.StartOffset -and $node.Extent.EndOffset -le $parent.Left.Extent.EndOffset) `
            -or ($parent -is [System.Management.Automation.Language.ParameterAst]) `
            -or ($parent -is [System.Management.Automation.Language.ForEachStatementAst] -and $parent.Variable -eq $node)
        if ($assigned) { $result.assigned += $name }
        else { $result.used += @{ start = $node.Extent.StartOffset; length = $node.Extent.EndOffset - $node.Extent.StartOffset; name = $name; splat = $node.Splatted } }
    }
    elseif ($node -is [System.Management.Automation.Language.CommandParameterAst] -and $node.ParameterName -match '^(OutVariable|ErrorVariable|WarningVariable|InformationVariable|PipelineVariable|ov|ev|wv|iv|pv)$') {
        # -OutVariable x dəyişəni yaradır
        $value = $node.Argument
        if ($value -eq $null) {
            $index = $node.Parent.CommandElements.IndexOf($node)
            if ($index -ge 0 -and $index + 1 -lt $node.Parent.CommandElements.Count) { $value = $node.Parent.CommandElements[$index + 1] }
        }
        if ($value -is [System.Management.Automation.Language.StringConstantExpressionAst]) { $result.assigned += $value.Value.TrimStart('+') }
    }
}

[Console]::Out.Write((ConvertTo-Json -Compress -Depth 5 -InputObject $result))

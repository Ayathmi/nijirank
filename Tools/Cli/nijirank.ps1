# Pass JSON values directly to the Python executable, without cmd.exe quoting.
$PSNativeCommandArgumentPassing = 'Standard'
if ($MyInvocation.ExpectingInput) {
    $input | python -X utf8 (Join-Path $PSScriptRoot 'nijirank.py') @args
} else {
    python -X utf8 (Join-Path $PSScriptRoot 'nijirank.py') @args
}
exit $LASTEXITCODE

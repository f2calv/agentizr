#!/usr/bin/env pwsh
#Requires -Version 7.6
<#
.SYNOPSIS
Preview a machine experiment or dispatch one approved instruction pair.
.DESCRIPTION
Uses the supplied request limits as hard bounds. Reserves a new report file before dispatch.
.PARAMETER DefinitionsUri
Trusted HTTPS agent definitions endpoint.
.PARAMETER Credential
Short-lived secure bearer token.
.PARAMETER Request
In-memory ExperimentRequest with operator-approved limits.
.PARAMETER Execute
Run after a matching preview. Omit to preview only.
.PARAMETER ReferenceDigest
Expected server instruction digest for the reference.
.PARAMETER DraftDigest
Expected server instruction digest for the alternative.
.PARAMETER ReportPath
New local file for the redacted report.
.EXAMPLE
./Invoke-AgentExperiment.ps1 -DefinitionsUri $uri -Credential $credential -Request $request
.NOTES
Requires a mapped activation caller and, for drafts, publish permission and host opt-in.
#>
[CmdletBinding(SupportsShouldProcess, DefaultParameterSetName = 'Preview')]
param(
    [Parameter(Mandatory)][uri] $DefinitionsUri,
    [Parameter(Mandatory)][securestring] $Credential,
    [Parameter(Mandatory)][hashtable] $Request,
    [Parameter(Mandatory, ParameterSetName = 'Run')][switch] $Execute,
    [Parameter(Mandatory, ParameterSetName = 'Run')][ValidatePattern('^[A-Fa-f0-9]{64}$')][string] $ReferenceDigest,
    [Parameter(Mandatory, ParameterSetName = 'Run')][ValidatePattern('^[A-Fa-f0-9]{64}$')][string] $DraftDigest,
    [Parameter(Mandatory, ParameterSetName = 'Run')][string] $ReportPath
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0

function Invoke-ExperimentRequest {
    if ($DefinitionsUri.Scheme -ne 'https' -or $DefinitionsUri.UserInfo -or $DefinitionsUri.Query -or
        $DefinitionsUri.Fragment -or $DefinitionsUri.AbsolutePath -notmatch '/api/v1/agents/[^/]+/definitions$') {
        throw 'Supply a trusted HTTPS machine definitions URI.'
    }
    $endpoint = "$DefinitionsUri/experiments"
    $http = @{
        Authentication = 'Bearer'; Token = $Credential; MaximumRedirection = 0
        Method = 'Post'; ContentType = 'application/json; charset=utf-8'; MaximumRetryCount = 0
    }
    $json = ConvertTo-Json -InputObject $Request -Depth 100 -Compress -WarningAction Stop
    $preview = Invoke-RestMethod @http -Uri "$endpoint/preview" -Body $json
    if (!$Execute) { return $preview }
    $budget = $preview.budgetPlan
    if (!$preview.ready -or !$preview.previewDigest -or $preview.cells.Count -ne 2 -or
        $Request.factor.kind -cne 'draft-instructions' -or
        $preview.cells[0].conditions.instructionsDigest -ne $ReferenceDigest -or
        $preview.cells[1].conditions.instructionsDigest -ne $DraftDigest -or
        @($preview.cells | Where-Object { !$_.supported -or $_.confoundingDifferences.Count }).Count -or
        $budget.currency -cne $Request.limits.currency -or
        $budget.maximumProviderRequests -gt $Request.limits.maxProviderRequests -or
        $budget.maximumElapsedSeconds -gt $Request.limits.maxElapsedSeconds -or
        $budget.maximumEstimatedSpend -gt $Request.limits.maxEstimatedSpend) {
        throw 'Preview does not match the approved draft pair and budget. Review it before dispatch.'
    }
    if (!$PSCmdlet.ShouldProcess($endpoint, 'Dispatch one billable experiment and save its report')) { return }
    $digest = ConvertTo-Json -InputObject $preview.previewDigest -Compress
    $body = '{"request":' + $json + ',"previewDigest":' + $digest + '}'
    $path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ReportPath)
    $file = [IO.File]::Open($path, 'CreateNew', 'Write', 'None')
    try {
        $report = Invoke-RestMethod @http -Uri $endpoint -Body $body
        $file.Write([Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $report -Depth 100 -Compress -WarningAction Stop)))
        return $report
    }
    finally {
        $file.Dispose()
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    try {
        Invoke-ExperimentRequest
    }
    catch {
        throw "Experiment failed ($($_.Exception.GetType().Name), line $($_.InvocationInfo.ScriptLineNumber)). Check preview, permissions and report path; reconcile any dispatch before retrying."
    }
}

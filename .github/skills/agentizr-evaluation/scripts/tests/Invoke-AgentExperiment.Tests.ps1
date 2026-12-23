#!/usr/bin/env pwsh
#Requires -Version 7.6
#Requires -Modules @{ ModuleName = 'Pester'; RequiredVersion = '5.7.1' }

Describe 'Machine experiment' {
    BeforeEach {
        $script:helper = Join-Path $PSScriptRoot '..\Invoke-AgentExperiment.ps1'
        $script:arguments = @{
            DefinitionsUri = 'https://example.com/api/v1/agents/example/definitions'
            AccessToken = ConvertTo-SecureString 'synthetic' -AsPlainText -Force
            Request = @{
                factor = @{ kind = 'draft-instructions' }
                limits = @{ maxProviderRequests = 4; maxElapsedSeconds = 30; maxEstimatedSpend = 1; currency = 'USD' }
            }
        }
        $script:run = @{
            ReferenceDigest = 'A' * 64; DraftDigest = 'B' * 64
            ReportPath = Join-Path $TestDrive 'result.json'; Execute = $true
        }
        $fixturePreview = @{
            ready = $true; previewDigest = 'approval'
            budgetPlan = @{ maximumProviderRequests = 4; maximumElapsedSeconds = 30; maximumEstimatedSpend = 1; currency = 'USD' }
            cells = @('A', 'B' | ForEach-Object {
                @{ conditions = @{ instructionsDigest = $_ * 64 }; supported = $true; confoundingDifferences = @() }
            })
        }
        Mock Invoke-RestMethod {
            if ($Uri -like '*/preview') { return $fixturePreview }
            if (($Body | ConvertFrom-Json).previewDigest -ne 'approval') { throw 'Wrong approval' }
            return @{ status = 'complete' }
        }
    }

    It 'previews without dispatch by default' {
        (& $helper @arguments).ready | Should -BeTrue
        Should -Invoke Invoke-RestMethod -Times 1 -Exactly
    }

    It 'refuses a changed draft before execution' {
        $run.DraftDigest = 'C' * 64
        { & $helper @arguments @run } | Should -Throw
        Should -Invoke Invoke-RestMethod -Times 1 -Exactly
    }

    It 'refuses a higher spend ceiling' {
        $fixturePreview.budgetPlan.maximumEstimatedSpend = 2
        { & $helper @arguments @run } | Should -Throw
        Should -Invoke Invoke-RestMethod -Times 1 -Exactly
    }

    It 'writes one report and blocks repeat dispatch to the same file' {
        (& $helper @arguments @run).status | Should -Be 'complete'
        (Get-Content -LiteralPath $run.ReportPath -Raw | ConvertFrom-Json).status | Should -Be 'complete'
        { & $helper @arguments @run } | Should -Throw
        Should -Invoke Invoke-RestMethod -ParameterFilter { $Uri -like '*/experiments' } -Times 1 -Exactly
    }
}

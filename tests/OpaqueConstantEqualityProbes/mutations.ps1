<#
.SYNOPSIS
    Mission OCE: the twelve mutations of the record (§7.5) and their baselines, on a worktree of the experimental branch.

.DESCRIPTION
    For each entry: the mutated file's exact content is saved, the mutation applied, then, in order, the Unit and the Security test
    projects are built and their filtered tests run, each process under the external watchdog of Invoke-Watched.ps1; the saved
    content is written back in a finally block, whatever happened, so any local change of that file unrelated to the mutation is kept
    (no git checkout). A test never runs when its build failed or was stopped, so no assembly of an earlier build is ever exercised,
    and the .trx files of an earlier run of the same entry are deleted before it starts. Each entry appends one JSON line to
    <Out>\mutation-status.jsonl: its status (baseline, tested, not-applicable when the pattern is absent, not-compilable,
    interrupted when the watchdog stopped a build or a test), the exit codes, the start time and the .trx paths. mutres.py classifies
    the tested entries as detected or surviving against the baseline of their variant, and counts nothing else (interrupted,
    not-compilable or stale results are reported, never classified).

.PARAMETER Only
    A wildcard pattern of the entries to run.

.PARAMETER MutationFile
    A PowerShell data file (.psd1) holding @{ Mutations = @( @{ Id; Variant; File; Old; New }, ... ) } to run instead of the built-in
    list (short reproductions).
#>
param(
    [string] $Only = '',
    [int] $LimitSeconds = 3600,
    [string] $Root = 'E:\wt\oce-mut',
    [string] $Out = 'E:\projets\oce-audit\mut',
    [string] $MutationFile = '',
    [string] $UnitFilter = 'FullyQualifiedName~OceVariantContractTests|FullyQualifiedName~ComparisonMemo|FullyQualifiedName~ExpressionComparer|FullyQualifiedName~DualSignConvention|FullyQualifiedName~OpaqueConstantInvariant|FullyQualifiedName~Effect|FullyQualifiedName~SignEquivariance',
    [string] $SecurityFilter = 'FullyQualifiedName~Expression'
)
$ErrorActionPreference = 'Continue'
. (Join-Path $PSScriptRoot 'edit-helper.ps1')
. (Join-Path $PSScriptRoot 'Invoke-Watched.ps1')
New-Item -ItemType Directory -Force $Out | Out-Null
$aborted = Join-Path $Out 'aborted.jsonl'
$statusFile = Join-Path $Out 'mutation-status.jsonl'
$mutations = @(
    @{ Id = 'BASE-D2gp'; Variant = 'D2gp' },
    @{ Id = 'BASE-D1gp'; Variant = 'D1gp' },
    @{ Id = 'BASE-D3gp'; Variant = 'D3gp' },
    @{ Id = 'M01-algebraic-calls-user-equals'; Variant = 'D2gp'; File = 'Utils\Expressions\ExpressionComparer.cs'; Old = 'Safe: publicFinal ? OceAuditVariant.PublicReference : ExpressionResourceBudget.AlgebraicComparisons'; New = 'Safe: publicFinal ? OceAuditVariant.PublicReference : false' },
    @{ Id = 'M02-public-hash-calls-user-hash'; Variant = 'D3gp'; File = 'Utils\Expressions\ExpressionComparer.cs'; Old = 'return Hash(simplified, new ParameterScopeStack(OceAuditVariant.PublicReference));'; New = 'return Hash(simplified, new ParameterScopeStack(false));' },
    @{ Id = 'M03-business-equality-as-proof'; Variant = 'D2gp'; File = 'Utils\Expressions\ExpressionComparer.cs'; Old = 'internal static bool IsKnownSafeConstantValue(object value) => value is string or bool or char or Enum'; New = 'internal static bool IsKnownSafeConstantValue(object value) => value is not null' },
    @{ Id = 'M04-homonymous-free-parameters'; Variant = 'D2gp'; File = 'Utils\Expressions\ExpressionComparer.cs'; Old = '            if (bindings is null) return ReferenceEquals(x, y);'; New = '            if (bindings is null) return ReferenceEquals(x, y) || (x.Name == y.Name && x.Type == y.Type);' },
    @{ Id = 'M05-public-memo-not-detached'; Variant = 'D1gp'; File = 'Utils\Expressions\ExpressionComparer.cs'; Old = '        using ExpressionSimplifier.ComparisonMemoScope callerMemoState = ExpressionSimplifier.DetachComparisonMemo(retain: false);
        return EqualsAfterFastPath(x, y, publicFinal: true);'; New = '        return EqualsAfterFastPath(x, y, publicFinal: true);' },
    @{ Id = 'M07-observed-memo-ignores-user-calls'; Variant = 'D1gp'; File = 'Utils\Expressions\ExpressionSimplifier.ObservedComparisonMemo.cs'; Old = '            if (ExpressionComparer.UserCodeInvocationCount == userCodeBefore) StoreObservedComparisonResult(key, result);'; New = '            StoreObservedComparisonResult(key, result);' },
    @{ Id = 'M08-guard-removed-in-algebraic'; Variant = 'D2gp'; File = 'Utils\Expressions\ExpressionResourceBudget.cs'; Old = '&& !(OceAuditVariant.NoGuard && session.Algebraic) && decision.Resolve();'; New = '&& !session.Algebraic && decision.Resolve();' },
    @{ Id = 'M09-narrowed-walk-ignores-extensions'; Variant = 'D2gp'; File = 'Utils\Expressions\ExpressionUserCodeReach.cs'; Old = '                    // An extension node, or a node class this walk does not know: never read, assumed to reach user code.
                    return true;'; New = '                    return !ConversionOnly;' },
    @{ Id = 'M10-getters-assumed-inert'; Variant = 'D2gp'; File = 'Utils\Expressions\ExpressionEffectAnalysis.cs'; Old = '        if (member.Member is not FieldInfo field || !ExpressionReflectionProvenance.IsRuntime(field)) return ExpressionEffects.Observable | Analyze(member.Expression);'; New = '        if (member.Member is not FieldInfo field || !ExpressionReflectionProvenance.IsRuntime(field)) return Analyze(member.Expression);' },
    @{ Id = 'M12-reentrant-public-inherits-algebraic'; Variant = 'D1gp'; File = 'Utils\Expressions\ExpressionResourceBudget.cs'; Old = '(OceAuditVariant.AlgebraicInComparer || owner is not Utils.Mathematics.Expressions.ExpressionComparer);'; New = '(OceAuditVariant.AlgebraicInComparer || owner is not Utils.Mathematics.Expressions.ExpressionComparer || Algebraic);' },
    @{ Id = 'M13-public-hash-by-reference'; Variant = 'D2gp'; File = 'Utils\Expressions\ExpressionComparer.cs'; Old = 'return Hash(simplified, new ParameterScopeStack(OceAuditVariant.PublicReference));'; New = 'return Hash(simplified, new ParameterScopeStack(true));' },
    @{ Id = 'M14-conversion-code-ignored'; Variant = 'D2gp'; File = 'Utils\Expressions\ExpressionUserCodeReach.cs'; Old = '            if (typeof(IConvertible).IsAssignableFrom(type)) return true;
            foreach (Type contract in type.GetInterfaces())
            {
                if (contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(INumber<>)) return true;
            }
        }'; New = '        }' }
)

if ($MutationFile -ne '') { $mutations = (Import-PowerShellDataFile $MutationFile).Mutations }

<#
.SYNOPSIS
    Runs one dotnet command under the watchdog; returns its exit code (124 when stopped).
#>
function Invoke-Dotnet([string] $label, [string[]] $arguments, [string] $log) {
    return Invoke-Watched -FilePath 'dotnet' -ArgumentList $arguments -LimitSeconds $LimitSeconds -AbortLog $aborted -OutputFile $log -Label $label
}

foreach ($mutation in $mutations) {
    if ($Only -ne '' -and $mutation.Id -notlike $Only) { continue }
    $id = $mutation.Id
    $started = Get-Date
    $unitTrx = Join-Path $Out "$id-unit.trx"
    $securityTrx = Join-Path $Out "$id-security.trx"
    Remove-Item $unitTrx, $securityTrx -ErrorAction SilentlyContinue
    $status = if ($mutation.File) { 'tested' } else { 'baseline' }
    $codes = [ordered]@{}
    $target = if ($mutation.File) { Join-Path $Root $mutation.File } else { $null }
    $original = if ($target) { [System.IO.File]::ReadAllBytes($target) } else { $null }
    try {
        if ($target) {
            try {
                Open-Src $target
                Rep $mutation.Old $mutation.New
                Save-Src
            }
            catch {
                $status = 'not-applicable'
            }
        }

        if ($status -ne 'not-applicable') {
            $env:OCE_EQ_VARIANT = $mutation.Variant
            $steps = @(
                @{ Name = 'buildUnit'; Args = @('build', (Join-Path $Root 'UtilsTest\UtilsTest.Unit.csproj'), '-c', 'Release', '--nologo', '--verbosity', 'quiet'); Log = "$Out\$id.build.log" },
                @{ Name = 'testUnit'; Args = @('test', (Join-Path $Root 'UtilsTest\UtilsTest.Unit.csproj'), '-c', 'Release', '--no-build', '--nologo', '--filter', $UnitFilter, '--logger', "trx;LogFileName=$id-unit.trx", '--results-directory', $Out); Log = "$Out\$id.unit.log" },
                @{ Name = 'buildSecurity'; Args = @('build', (Join-Path $Root 'UtilsTest.Security\UtilsTest.Security.csproj'), '-c', 'Release', '--nologo', '--verbosity', 'quiet'); Log = "$Out\$id.build2.log" },
                @{ Name = 'testSecurity'; Args = @('test', (Join-Path $Root 'UtilsTest.Security\UtilsTest.Security.csproj'), '-c', 'Release', '--no-build', '--nologo', '--filter', $SecurityFilter, '--logger', "trx;LogFileName=$id-security.trx", '--results-directory', $Out); Log = "$Out\$id.security.log" })
            foreach ($step in $steps) {
                $code = Invoke-Dotnet "$($mutation.Variant)-$id-$($step.Name)" $step.Args $step.Log
                $codes[$step.Name] = $code
                if ($code -eq 124) { $status = 'interrupted'; break }
                # A failed build stops the entry: its tests would run an assembly of an earlier build.
                if ($step.Name -like 'build*' -and $code -ne 0) { $status = 'not-compilable'; break }
            }
        }
    }
    finally {
        if ($target) { [System.IO.File]::WriteAllBytes($target, $original) }
        Remove-Item Env:\OCE_EQ_VARIANT -ErrorAction SilentlyContinue
    }

    $record = [ordered]@{ id = $id; variant = $mutation.Variant; status = $status; codes = $codes; started = $started.ToString('o'); unitTrx = $unitTrx; securityTrx = $securityTrx }
    Add-Content $statusFile ($record | ConvertTo-Json -Compress)
    Add-Content (Join-Path $Out 'progress.txt') ((Get-Date -Format o) + " $id $status")
}
Add-Content (Join-Path $Out 'progress.txt') 'ALL DONE'
<#
.SYNOPSIS
    Mission OCE: the twelve mutations of the record (§7.5), each applied to a separate worktree of the experimental branch, built,
    tested against the contract, comparer, memo, dual, opaque, effect and equivariance classes (Unit) and the expression Security
    tests, then restored by git checkout. Every build and test process runs under the external watchdog of Invoke-Watched.ps1 (a
    stopped process returns 124 and is recorded in <out>\aborted.jsonl). Paths are those of the audit workstation; adapt them.
#>
param([string]$Only = '', [int]$LimitSeconds = 3600)
$ErrorActionPreference = 'Continue'
. (Join-Path $PSScriptRoot 'edit-helper.ps1')
. (Join-Path $PSScriptRoot 'Invoke-Watched.ps1')
$root = 'E:\wt\oce-mut'
$out = 'E:\projets\oce-audit\mut'
New-Item -ItemType Directory -Force $out | Out-Null
$unitFilter = 'FullyQualifiedName~OceVariantContractTests|FullyQualifiedName~ComparisonMemo|FullyQualifiedName~ExpressionComparer|FullyQualifiedName~DualSignConvention|FullyQualifiedName~OpaqueConstantInvariant|FullyQualifiedName~Effect|FullyQualifiedName~SignEquivariance'
$securityFilter = 'FullyQualifiedName~Expression'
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
foreach ($mutation in $mutations) {
    if ($Only -ne '' -and $mutation.Id -notlike $Only) { continue }
    $id = $mutation.Id
    if ($mutation.File) {
        Open-Src (Join-Path $root $mutation.File)
        Rep $mutation.Old $mutation.New
        Save-Src
    }
    $env:OCE_EQ_VARIANT = $mutation.Variant
    $aborted = Join-Path $out 'aborted.jsonl'
    $codes = @(
        (Invoke-Watched -FilePath 'dotnet' -ArgumentList @('build', (Join-Path $root 'UtilsTest\UtilsTest.Unit.csproj'), '-c', 'Release', '--nologo', '--verbosity', 'quiet') -LimitSeconds $LimitSeconds -AbortLog $aborted -OutputFile "$out\$id.build.log"),
        (Invoke-Watched -FilePath 'dotnet' -ArgumentList @('build', (Join-Path $root 'UtilsTest.Security\UtilsTest.Security.csproj'), '-c', 'Release', '--nologo', '--verbosity', 'quiet') -LimitSeconds $LimitSeconds -AbortLog $aborted -OutputFile "$out\$id.build2.log"),
        (Invoke-Watched -FilePath 'dotnet' -ArgumentList @('test', (Join-Path $root 'UtilsTest\UtilsTest.Unit.csproj'), '-c', 'Release', '--no-build', '--nologo', '--filter', $unitFilter, '--logger', "trx;LogFileName=$id-unit.trx", '--results-directory', $out) -LimitSeconds $LimitSeconds -AbortLog $aborted -OutputFile "$out\$id.unit.log"),
        (Invoke-Watched -FilePath 'dotnet' -ArgumentList @('test', (Join-Path $root 'UtilsTest.Security\UtilsTest.Security.csproj'), '-c', 'Release', '--no-build', '--nologo', '--filter', $securityFilter, '--logger', "trx;LogFileName=$id-security.trx", '--results-directory', $out) -LimitSeconds $LimitSeconds -AbortLog $aborted -OutputFile "$out\$id.security.log"))
    if ($codes -contains 124) { Add-Content "$out\progress.txt" ((Get-Date -Format o) + " $id STOPPED BY WATCHDOG (exit codes $($codes -join ',')): its results are not counted") }
    if ($mutation.File) { git -C $root checkout -- $mutation.File }
    Add-Content "$out\progress.txt" ((Get-Date -Format o) + " $id done")
}
Remove-Item Env:\OCE_EQ_VARIANT -ErrorAction SilentlyContinue
Add-Content "$out\progress.txt" 'ALL DONE'

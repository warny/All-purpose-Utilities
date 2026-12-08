# Mission OCE-I: the mutations of the integrated D1g engine (§7.5 of the OCE record, adapted, and the mutations of the integration
# brief §29), run by mutations.ps1 -MutationFile on a worktree of the integration branch. Variant is a label only (the integrated
# engine has no switch); every Old fragment must occur exactly once in its file.
@{
    Mutations = @(
        @{ Id = 'BASE-integrated'; Variant = 'integrated-D1g' },
        @{ Id = 'M01-algebraic-calls-user-equals'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionComparer.cs'; Old = '        if (policy != ExpressionComparisonPolicy.PublicLegacy && !knownSafe)'; New = '        if (policy == ExpressionComparisonPolicy.RawGrouping && !knownSafe)' },
        @{ Id = 'M03-business-equality-as-proof'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionComparer.cs'; Old = 'internal static bool IsKnownSafeConstantValue(object value) => value is string or bool or char or Enum;'; New = 'internal static bool IsKnownSafeConstantValue(object value) => value is not null;' },
        @{ Id = 'M04-homonymous-free-parameters'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionComparer.cs'; Old = '            if (bindings is null) return ReferenceEquals(x, y);'; New = '            if (bindings is null) return ReferenceEquals(x, y) || (x.Name == y.Name && x.Type == y.Type);' },
        @{ Id = 'M05-public-memo-not-detached'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionComparer.cs'; Old = '        using ExpressionSimplifier.ComparisonMemoScope callerMemoState = ExpressionSimplifier.DetachComparisonMemo(retain: false);
        Expression simplifiedX = SimplifyForComparison(x);'; New = '        Expression simplifiedX = SimplifyForComparison(x);' },
        @{ Id = 'M07-observed-memo-ignores-user-calls'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionSimplifier.ObservedComparisonMemo.cs'; Old = '            if (ExpressionComparer.UserCodeInvocationCount == userCodeBefore) StoreObservedComparisonResult(key, result);'; New = '            StoreObservedComparisonResult(key, result);' },
        @{ Id = 'M08-guard-removed-in-algebraic'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionResourceBudget.cs'; Old = '        && decision.Resolve(GuardRisks(session.ComparisonPolicy));'; New = '        && session.ComparisonPolicy != ExpressionComparisonPolicy.Algebraic && decision.Resolve(GuardRisks(session.ComparisonPolicy));' },
        @{ Id = 'M09-walk-ignores-extensions'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionUserCodeReach.cs'; Old = '                    // An extension node, or a node class this walk does not know: never read, assumed to reach user code.
                    return ExpressionUserCodeRisk.OpaqueNode;'; New = '                    return ExpressionUserCodeRisk.None;' },
        @{ Id = 'M10-getters-assumed-inert'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionEffectAnalysis.cs'; Old = '        if (member.Member is not FieldInfo field || !ExpressionReflectionProvenance.IsRuntime(field)) return ExpressionEffects.Observable | Analyze(member.Expression);'; New = '        if (member.Member is not FieldInfo field || !ExpressionReflectionProvenance.IsRuntime(field)) return Analyze(member.Expression);' },
        @{ Id = 'M12-reentrant-public-inherits-algebraic'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionResourceBudget.cs'; Old = '            Utils.Mathematics.Expressions.ExpressionComparer => ExpressionComparisonPolicy.PublicLegacy,'; New = '            Utils.Mathematics.Expressions.ExpressionComparer => OperationDepth > 0 ? ComparisonPolicy : ExpressionComparisonPolicy.PublicLegacy,' },
        @{ Id = 'M13-public-hash-by-reference'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionComparer.cs'; Old = '            return Hash(simplified, new ParameterScopeStack());'; New = '            return Hash(simplified, new ParameterScopeStack(safeConstantsOnly: true));' },
        @{ Id = 'M14-conversion-code-ignored'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionUserCodeReach.cs'; Old = '        if (typeof(IConvertible).IsAssignableFrom(type)) risks |= ExpressionUserCodeRisk.Conversion;
        foreach (Type contract in type.GetInterfaces())
        {
            if (contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(INumber<>)) risks |= ExpressionUserCodeRisk.Conversion;
        }'; New = '' },
        @{ Id = 'M15-decision-shared-across-policies'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionResourceBudget.cs'; Old = 'if (enclosing is not null && enclosingPolicy == policy && (UserCodeInherited'; New = 'if (enclosing is not null && (UserCodeInherited' },
        @{ Id = 'M16-historical-decision-in-algebraic'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionResourceBudget.cs'; Old = '        && decision.Resolve(GuardRisks(session.ComparisonPolicy));'; New = '        && decision.Resolve(ExpressionUserCodeRisk.All);' },
        @{ Id = 'M17-policy-not-restored'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionResourceBudget.cs'; Old = '            ComparisonPolicy = scope.ComparisonPolicy;'; New = '' },
        @{ Id = 'M18-foreign-metadata-compared-by-its-equals'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionComparer.cs'; Old = '            if (Policy != ExpressionComparisonPolicy.Algebraic) return object.Equals(x, y);'; New = '            return object.Equals(x, y);' },
        @{ Id = 'M19-fast-path-bypasses-provenance'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionResourceBudget.cs'; Old = '            && !decision.Resolve(ExpressionUserCodeRisk.ForeignMetadata);'; New = '            || IsActive;' },
        @{ Id = 'M20-raw-grouping-changed'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionComparer.cs'; Old = 'new ParameterBindingContext(ExpressionComparisonPolicy.RawGrouping)'; New = 'new ParameterBindingContext(ExpressionComparisonPolicy.Algebraic)' },
        @{ Id = 'M22-creation-type-read-unguarded'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionUserCodeReach.cs'; Old = '                    ExpressionUserCodeRisk risks = Risk(creation.Constructor) | TypeRisk(creation, ref _typeMemo);'; New = '                    ExpressionUserCodeRisk risks = Risk(creation.Constructor) | Risk(creation.Type);' },
        @{ Id = 'M23-index-type-read-unguarded'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionUserCodeReach.cs'; Old = '                    return Risk(index.Indexer) | TypeRisk(index, ref _typeMemo);'; New = '                    return Risk(index.Indexer) | Risk(index.Type);' },
        @{ Id = 'M24-indirect-type-chain-ignored'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionUserCodeReach.cs'; Old = '                ConditionalExpression conditional => conditional.IfTrue,'; New = '' },
        @{ Id = 'M25-foreign-declared-type-looked-up'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionUserCodeReach.cs'; Old = '        if (IsForeign(constant.Type))
        {'; New = '        if (false)
        {' },
        @{ Id = 'M26-positive-decision-shared'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionResourceBudget.cs'; Old = 'if (enclosing is not null && enclosingPolicy == policy && root is null && secondRoot is null)'; New = 'if (enclosing is not null && enclosingPolicy == policy && ((root is null && secondRoot is null) || enclosing.IsKnownPossible(GuardRisks(policy))))' },
        @{ Id = 'M27-foreign-parameter-type-accepted'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionComparer.cs'; Old = '            if (context.Policy == ExpressionComparisonPolicy.Algebraic && (ExpressionUserCodeReach.IsForeign(xp.Type) || ExpressionUserCodeReach.IsForeign(yp.Type)))'; New = '            if (false)' },
        @{ Id = 'M28-type-memo-not-kept'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionUserCodeReach.cs'; Old = '            memo ??= new TypeReadRiskMemo();'; New = '            memo = new TypeReadRiskMemo();' },
        @{ Id = 'M29-element-type-rule-ignored'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionUserCodeReach.cs'; Old = '            if (chain[i] is IndexExpression { Object: { } operand } && suffix.Risk == ExpressionUserCodeRisk.None && IsForeign(operand.Type))'; New = '            if (false && chain[i] is IndexExpression { Object: { } operand } && suffix.Risk == ExpressionUserCodeRisk.None && IsForeign(operand.Type))' },
        @{ Id = 'M30-decision-answers-not-recorded'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionResourceBudget.cs'; Old = '                if (decision._parent is null) continue;
                (possible ?'; New = '                if (decision._parent is not null) continue;
                (possible ?' },
        @{ Id = 'M31-known-possible-recursive'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionResourceBudget.cs'; Old = '            for (UserCodeDecision? decision = this; decision is not null; decision = decision._parent)
            {
                if (decision.IsKnownPossibleHere(risks)) return true;
            }

            return false;'; New = '            return IsKnownPossibleHere(risks) || (_parent is not null && _parent.IsKnownPossible(risks));' },
        @{ Id = 'M21-algebraic-falls-back-to-public'; Variant = 'integrated-D1g'; File = 'Utils\Expressions\ExpressionResourceBudget.cs'; Old = '            ?? throw new InvalidOperationException("A rule comparison must run inside an expression operation, which selects its comparison policy.");'; New = '            ?? ExpressionComparisonPolicy.PublicLegacy;' }
    )
}

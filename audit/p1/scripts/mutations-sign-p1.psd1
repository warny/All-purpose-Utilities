# Mission SIGN-P1: the mutations of the integrated factoring of opposite coefficients (§24 of the brief, adapted to the production
# retained: residual case of AdditionOfEqualsElements, F3 guard, binary finishing pre-test). Run by mutations.ps1 -MutationFile on a
# worktree of the production branch. Every Old fragment must occur exactly once in its file.
@{
    Mutations = @(
        @{ Id = 'BASE-p1'; Variant = 'p1' },
        @{ Id = 'M01-recognition-disabled'; Variant = 'p1'; File = 'Utils\Expressions\ExpressionSimplifier.OppositeCoefficients.cs'; Old = '        if (t_oppositeCoefficientFactoringDisabled || t_dualSignConventionDisabled || !StabilizesRebuiltForms) return false;'; New = '        return false;' },
        @{ Id = 'M02-non-opposite-coefficients'; Variant = 'p1'; File = 'Utils\Expressions\ExpressionSimplifier.OppositeCoefficients.cs'; Old = '            (double a, double b) => a == -b,'; New = '            (double a, double b) => a == -b || a == b,' },
        @{ Id = 'M03-approximate-magnitudes'; Variant = 'p1'; File = 'Utils\Expressions\ExpressionSimplifier.OppositeCoefficients.cs'; Old = '            (double a, double b) => a == -b,'; New = '            (double a, double b) => Math.Abs(a + b) <= 1e-12 * Math.Abs(a),' },
        @{ Id = 'M04-difference-inverted'; Variant = 'p1'; File = 'Utils\Expressions\ExpressionSimplifier.OppositeCoefficients.cs'; Old = '        factored = BuildOrientedFactoredProduct(ExpressionType.Subtract, positiveFactor, negativeFactor, positiveCoefficient);'; New = '        factored = BuildOrientedFactoredProduct(ExpressionType.Subtract, negativeFactor, positiveFactor, positiveCoefficient);' },
        @{ Id = 'M05-coefficient-sign-inverted'; Variant = 'p1'; File = 'Utils\Expressions\ExpressionSimplifier.OppositeCoefficients.cs'; Old = '            ? (rightFactor, leftFactor, rightCoefficient)
            : (leftFactor, rightFactor, leftCoefficient);'; New = '            ? (rightFactor, leftFactor, leftCoefficient)
            : (leftFactor, rightFactor, rightCoefficient);' },
        @{ Id = 'M06-minimal-integer-admitted'; Variant = 'p1'; File = 'Utils\Expressions\ExpressionSimplifier.DualSignConvention.cs'; Old = '            int value when type == typeof(int) => (value < -1 || value > 1) && value != int.MinValue,'; New = '            int value when type == typeof(int) => value < -1 || value > 1,' },
        @{ Id = 'M07-checked-product-admitted'; Variant = 'p1'; File = 'Utils\Expressions\ExpressionSimplifier.DualSignConvention.cs'; Old = '        if (term is not BinaryExpression { NodeType: ExpressionType.Multiply } multiply) return false;'; New = '        if (term is not BinaryExpression { NodeType: ExpressionType.Multiply or ExpressionType.MultiplyChecked } multiply) return false;' },
        @{ Id = 'M08-custom-operator-admitted'; Variant = 'p1'; File = 'Utils\Expressions\ExpressionSimplifier.DualSignConvention.cs'; Old = '        if (!IsOrdinaryBinaryArithmetic(multiply) || constant.Type != multiply.Type || !IsDualCoefficient(constant)) return false;'; New = '        if (constant.Type != multiply.Type || !IsDualCoefficient(constant)) return false;' },
        @{ Id = 'M09-user-code-guard-bypassed'; Variant = 'p1'; File = 'Utils\Expressions\ExpressionSimplifier.OppositeCoefficients.cs'; Old = '        if (ExpressionResourceBudget.UserCodeReachable)
        {
            if (statistics is not null) statistics.OppositeCoefficientSuspensions++;
            return false;
        }'; New = '' },
        @{ Id = 'M10-derived-simplifiers-admitted'; Variant = 'p1'; File = 'Utils\Expressions\ExpressionSimplifier.OppositeCoefficients.cs'; Old = '        if (t_oppositeCoefficientFactoringDisabled || t_dualSignConventionDisabled || !StabilizesRebuiltForms) return false;'; New = '        if (t_oppositeCoefficientFactoringDisabled || t_dualSignConventionDisabled) return false;' },
        @{ Id = 'M11-public-comparer-in-f3-guard'; Variant = 'p1'; File = 'Utils\Expressions\ExpressionSimplifier.OppositeCoefficients.cs'; Old = '        return IsAdmissibleSum(first) && IsAdmissibleSum(second) && RelateSums(first, second) != SumRelation.Different;'; New = '        return ExpressionComparer.Default.Equals(first.Sum, second.Sum);' },
        @{ Id = 'M12-f3-guard-removed'; Variant = 'p1'; File = 'Utils\Expressions\ExpressionSimplifier.OppositeCoefficients.cs'; Old = '        if (IsRelatedSumFactorPair(left, right)) return false;'; New = '' },
        @{ Id = 'M13-pretest-not-extended'; Variant = 'p1'; File = 'Utils\Expressions\ExpressionSimplifier.BinaryFinishing.cs'; Old = '            || BoundedRawEquals(b, d, pending)
            || HasOppositeCoefficients(left, right);'; New = '            || BoundedRawEquals(b, d, pending);' },
        @{ Id = 'M14-constant-factor-admitted'; Variant = 'p1'; File = 'Utils\Expressions\ExpressionSimplifier.OppositeCoefficients.cs'; Old = '        if (leftFactor is ConstantExpression || rightFactor is ConstantExpression) return false;'; New = '' },
        @{ Id = 'M15-priority-over-historical-factors'; Variant = 'p1'; File = 'Utils\Expressions\ExpressionSimplifier.cs'; Old = '            var equalityProbe = new FactorEqualityProbe();
            bool leadingEqual = !leftAugmented && !rightAugmented && equalityProbe.Equals(leftleft, rightleft);'; New = '            if (!leftAugmented && !rightAugmented && TryFactorOppositeCoefficients(left, right, out Expression? first)) return first;
            var equalityProbe = new FactorEqualityProbe();
            bool leadingEqual = !leftAugmented && !rightAugmented && equalityProbe.Equals(leftleft, rightleft);' },
        @{ Id = 'M16-dual-switch-ignored'; Variant = 'p1'; File = 'Utils\Expressions\ExpressionSimplifier.OppositeCoefficients.cs'; Old = '        if (t_oppositeCoefficientFactoringDisabled || t_dualSignConventionDisabled || !StabilizesRebuiltForms) return false;'; New = '        if (t_oppositeCoefficientFactoringDisabled || !StabilizesRebuiltForms) return false;' }
    )
}

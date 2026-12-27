using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utils.Data.Sql;
using Utils.Parser.Runtime;

namespace UtilsTests.Data;

/// <summary>
/// Tests the SQL parser integration that prefers the generated <c>Utils.Parser</c> grammar.
/// </summary>
[TestClass]
public sealed class UtilsParserSqlQueryParserTests
{
    [TestMethod]
    public void ParseSimpleSelectStatement()
    {
        const string sql = "SELECT id, name";

        SqlQuery query = SqlQueryAnalyzer.Parse(sql);

        Assert.IsInstanceOfType(query.RootStatement, typeof(SqlSelectStatement));
        var statement = (SqlSelectStatement)query.RootStatement;
        Assert.AreEqual("id, name", statement.Select.ToSql());
        Assert.AreEqual(sql, query.ToSql());
    }

    [TestMethod]
    public void SqlQueryGrammar_EnablesCaseInsensitiveOption()
    {
        var grammar = SqlQueryGrammar.Build();

        Assert.IsNotNull(grammar.Options);
        Assert.AreEqual("true", grammar.Options!.Values["caseInsensitive"]);
    }

    [TestMethod]
    public void SqlQueryGrammar_LexesLowercaseKeywords()
    {
        var grammar = new CompiledGrammar(SqlQueryGrammar.Build());
        var tokens = grammar.Tokenize("select id, name from accounts").ToList();

        CollectionAssert.AreEqual(
            new[] { "SELECT", "IDENTIFIER", "COMMA", "IDENTIFIER", "FROM", "IDENTIFIER" },
            tokens.Select(token => token.RuleName).ToList());
    }

    /// <summary>A block comment of any length is skipped, and the one that follows is separate.</summary>
    [TestMethod]
    public void SqlQueryGrammar_SkipsBlockComments()
    {
        var grammar = new CompiledGrammar(SqlQueryGrammar.Build());
        var tokens = grammar.Tokenize("select /* the, key */ id /* from\n other **/ from accounts").ToList();

        CollectionAssert.AreEqual(
            new[] { "SELECT", "IDENTIFIER", "FROM", "IDENTIFIER" },
            tokens.Select(token => token.RuleName).ToList());
    }

    [TestMethod]
    public void SqlQueryGrammar_LexesMixedCaseWithRecursiveKeywords()
    {
        var grammar = new CompiledGrammar(SqlQueryGrammar.Build());
        var tokens = grammar.Tokenize("wItH rEcUrSiVe cte AS (sElEcT id FrOm accounts)").ToList();

        CollectionAssert.AreEqual(
            new[] { "WITH", "RECURSIVE", "IDENTIFIER", "AS", "LPAREN", "SELECT", "IDENTIFIER", "FROM", "IDENTIFIER", "RPAREN" },
            tokens.Select(token => token.RuleName).ToList());
    }

    [TestMethod]
    public void SqlParserParse_DeclaresGrammarProviderForStringSyntaxHighlighting()
    {
        MethodInfo parseMethod = typeof(UtilsParserSqlQueryParser).GetMethod(nameof(UtilsParserSqlQueryParser.Parse), BindingFlags.Instance | BindingFlags.Public)!;
        ParameterInfo sqlParameter = parseMethod.GetParameters().Single();
        var attribute = sqlParameter.GetCustomAttribute<StringSyntaxAttribute>();

        Assert.IsNotNull(attribute);
        Assert.AreEqual(SqlQueryGrammar.StringSyntaxName, attribute.Syntax);
        CollectionAssert.AreEqual(new object[] { typeof(SqlQueryGrammar) }, attribute.Arguments.ToArray());
    }

    /// <summary>
    /// Verifies that a SELECT with a FROM clause produces a non-null <see cref="SqlSelectStatement.From"/> segment.
    /// </summary>
    [TestMethod]
    public void ParseSelectWithFrom_ExtractsFromSegment()
    {
        SqlQuery query = SqlQueryAnalyzer.Parse("SELECT a FROM t");

        var statement = (SqlSelectStatement)query.RootStatement;
        Assert.IsNotNull(statement.From, "FROM segment must not be null");
        Assert.AreEqual("t", statement.From!.ToSql().Trim());
    }

    /// <summary>
    /// Verifies that a SELECT with FROM and WHERE produces non-null segments for both clauses.
    /// </summary>
    [TestMethod]
    public void ParseSelectWithFromAndWhere_ExtractsBothSegments()
    {
        SqlQuery query = SqlQueryAnalyzer.Parse("SELECT a FROM t WHERE x = 1");

        var statement = (SqlSelectStatement)query.RootStatement;
        Assert.IsNotNull(statement.From, "FROM segment must not be null");
        Assert.IsNotNull(statement.Where, "WHERE segment must not be null");
    }

    /// <summary>
    /// Verifies that DISTINCT is correctly detected when the keyword is present.
    /// </summary>
    [TestMethod]
    public void ParseSelectDistinct_IsDistinctTrue()
    {
        SqlQuery query = SqlQueryAnalyzer.Parse("SELECT DISTINCT a FROM t");

        var statement = (SqlSelectStatement)query.RootStatement;
        Assert.IsTrue(statement.IsDistinct);
    }
}

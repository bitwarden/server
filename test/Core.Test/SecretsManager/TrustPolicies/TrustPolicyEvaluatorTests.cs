using System.Text.Json;
using Bit.Core.SecretsManager.TrustPolicies;
using Xunit;

namespace Bit.Core.Test.SecretsManager.TrustPolicies;

public class TrustPolicyEvaluatorTests
{
    private readonly TrustPolicyEvaluator _sut = new();

    private static JsonElement Payload(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static TrustPolicy K8s(string ns, string sa, Guid? id = null)
    {
        Assert.True(KubernetesTrustPolicyTemplate.TryCompile(ns, sa, out var doc));
        return new TrustPolicy(id ?? Guid.NewGuid(), TrustPolicyConstants.TemplateKubernetes, doc!);
    }

    private static TrustPolicy Custom(string op, string? value, params string[] path) =>
        new(Guid.NewGuid(), null, new TrustPolicyDocument(1, [new TrustPolicyCondition(path, op, value)]));

    private Guid? Eval(string json, params TrustPolicy[] policies) =>
        _sut.FindMatchingPolicy(policies, Payload(json));

    [Fact]
    public void K8s_ExactMatch_ReturnsId()
    {
        var p = K8s("prod", "eso");
        Assert.Equal(p.Id, Eval("""{"sub":"system:serviceaccount:prod:eso"}""", p));
    }

    [Theory]
    [InlineData("system:serviceaccount:prod-sandbox:eso")]
    [InlineData("system:serviceaccount:prod:eso2")]
    [InlineData("system:serviceaccount:PROD:eso")]
    [InlineData("System:ServiceAccount:prod:eso")]
    [InlineData("system:serviceaccount:prod:eso ")]
    [InlineData("system:serviceaccount:prоd:eso")] // Cyrillic o
    [InlineData("system:serviceaccount:prod:еso")] // Cyrillic e
    [InlineData("")]
    public void K8s_NonMatchingSub_Denies(string sub)
    {
        var json = JsonSerializer.Serialize(new { sub });
        Assert.Null(Eval(json, K8s("prod", "eso")));
    }

    [Theory]
    [InlineData("""{"sub":["system:serviceaccount:prod:eso"]}""")]
    [InlineData("""{"sub":{"a":"system:serviceaccount:prod:eso"}}""")]
    [InlineData("""{"sub":123}""")]
    [InlineData("""{"sub":true}""")]
    [InlineData("""{"sub":null}""")]
    [InlineData("""{"other":"x"}""")]
    [InlineData("""{}""")]
    [InlineData("""[]""")]
    [InlineData("\"str\"")]
    public void K8s_NonStringOrMissingSub_Denies(string json)
    {
        Assert.Null(Eval(json, K8s("prod", "eso")));
    }

    [Fact]
    public void Or_AcrossPolicies_ReturnsMatchingOne()
    {
        var a = K8s("a", "x");
        var b = K8s("b", "y");
        Assert.Equal(b.Id, Eval("""{"sub":"system:serviceaccount:b:y"}""", a, b));
    }

    [Fact]
    public void NoPolicies_Denies() => Assert.Null(Eval("""{"sub":"x"}"""));

    [Fact]
    public void ZeroConditions_Denies()
    {
        var p = new TrustPolicy(Guid.NewGuid(), null, new TrustPolicyDocument(1, []));
        Assert.Null(Eval("""{"sub":"x"}""", p));
    }

    [Fact]
    public void NullConditions_Denies()
    {
        var p = new TrustPolicy(Guid.NewGuid(), null, new TrustPolicyDocument(1, null!));
        Assert.Null(Eval("""{"sub":"x"}""", p));
    }

    [Fact]
    public void UnknownVersion_Denies()
    {
        var p = new TrustPolicy(Guid.NewGuid(), null,
            new TrustPolicyDocument(2, [new TrustPolicyCondition(["sub"], "equals", "x")]));
        Assert.Null(Eval("""{"sub":"x"}""", p));
    }

    [Theory]
    [InlineData("notIn")]
    [InlineData("contains")]
    [InlineData("EQUALS")]
    [InlineData("")]
    public void NonEqualsOp_Denies(string op)
    {
        Assert.Null(Eval("""{"sub":"x"}""", Custom(op, "y", "sub")));
        Assert.Null(Eval("""{"sub":"x"}""", Custom(op, "x", "sub")));
    }

    [Fact]
    public void NullValue_Denies() => Assert.Null(Eval("""{"sub":"x"}""", Custom("equals", null, "sub")));

    [Fact]
    public void EmptyStringValue_Denies()
    {
        Assert.Null(Eval("""{"sub":""}""", Custom("equals", "", "sub")));
        Assert.Null(Eval("""{"sub":"x"}""", Custom("equals", "", "sub")));
    }

    [Fact]
    public void DuplicateJsonKeys_LastValueWins()
    {
        // System.Text.Json resolves duplicate keys to the last occurrence; the policy is
        // evaluated against that same value, never an earlier one.
        var json = """{"sub":"system:serviceaccount:evil:x","sub":"system:serviceaccount:prod:eso"}""";
        Assert.Null(Eval(json, K8s("evil", "x")));
        var p = K8s("prod", "eso");
        Assert.Equal(p.Id, Eval(json, p));
    }

    [Fact]
    public void EmptyPath_Denies() => Assert.Null(Eval("""{"sub":"x"}""", Custom("equals", "x")));

    [Fact]
    public void NullPath_Denies()
    {
        var p = new TrustPolicy(Guid.NewGuid(), null,
            new TrustPolicyDocument(1, [new TrustPolicyCondition(null!, "equals", "x")]));
        Assert.Null(Eval("""{"sub":"x"}""", p));
    }

    [Fact]
    public void CustomPolicy_NestedPath_Denies()
    {
        var p = Custom("equals", "pod-1", "kubernetes.io", "pod", "name");
        Assert.Null(Eval("""{"kubernetes.io":{"pod":{"name":"pod-1"}}}""", p));
    }

    [Theory]
    [InlineData("""{"a":"x"}""")]
    [InlineData("""{"a":{"c":"x"}}""")]
    [InlineData("""{"a":[{"b":"x"}]}""")]
    public void NestedPath_MissingOrNonObjectIntermediate_Denies(string json)
    {
        Assert.Null(Eval(json, Custom("equals", "x", "a", "b")));
    }

    [Fact]
    public void CustomPolicy_MultipleConditions_Denies()
    {
        var p = new TrustPolicy(Guid.NewGuid(), null, new TrustPolicyDocument(1,
        [
            new TrustPolicyCondition(["a"], "equals", "1"),
            new TrustPolicyCondition(["b"], "equals", "2"),
        ]));
        Assert.Null(Eval("""{"a":"1","b":"2"}""", p));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("custom")]
    [InlineData("github")]
    [InlineData("Kubernetes")]
    [InlineData("kubernetes ")]
    public void NullEmptyOrUnknownTemplate_Denies(string? template)
    {
        // Even a document identical to the compiled kubernetes one must not match without the template.
        Assert.True(KubernetesTrustPolicyTemplate.TryCompile("prod", "eso", out var doc));
        var p = new TrustPolicy(Guid.NewGuid(), template, doc!);
        Assert.Null(Eval("""{"sub":"system:serviceaccount:prod:eso"}""", p));
    }

    [Fact]
    public void UnknownTemplate_Denies()
    {
        var p = new TrustPolicy(Guid.NewGuid(), "github",
            new TrustPolicyDocument(1, [new TrustPolicyCondition(["sub"], "equals", "x")]));
        Assert.Null(Eval("""{"sub":"x"}""", p));
    }

    [Theory]
    [InlineData("equals", "sub", "system:serviceaccount:prod:eso", 2)] // two conditions
    [InlineData("notIn", "sub", "system:serviceaccount:prod:eso", 1)]
    [InlineData("equals", "aud", "system:serviceaccount:prod:eso", 1)]
    [InlineData("equals", "sub", "system:serviceaccount:prod", 1)]
    [InlineData("equals", "sub", "system:serviceaccount:Prod:eso", 1)]
    [InlineData("equals", "sub", "system:serviceaccount:prod:eso:x", 1)]
    [InlineData("equals", "sub", "other:prod:eso", 1)]
    [InlineData("equals", "sub", null, 1)]
    public void K8sTemplate_ViolatingInvariants_Denies(string op, string claim, string? value, int count)
    {
        var conds = Enumerable.Range(0, count).Select(_ => new TrustPolicyCondition([claim], op, value)).ToList();
        var p = new TrustPolicy(Guid.NewGuid(), "kubernetes", new TrustPolicyDocument(1, conds));
        Assert.Null(Eval("""{"sub":"system:serviceaccount:prod:eso","aud":"system:serviceaccount:prod:eso"}""", p));
    }

    [Fact]
    public void K8sTemplate_MultiSegmentPath_Denies()
    {
        var p = new TrustPolicy(Guid.NewGuid(), "kubernetes", new TrustPolicyDocument(1,
            [new TrustPolicyCondition(["sub", "x"], "equals", "system:serviceaccount:prod:eso")]));
        Assert.Null(Eval("""{"sub":{"x":"system:serviceaccount:prod:eso"}}""", p));
    }

    [Fact]
    public void K8sTemplate_WrongVersion_Denies()
    {
        var p = new TrustPolicy(Guid.NewGuid(), "kubernetes", new TrustPolicyDocument(2,
            [new TrustPolicyCondition(["sub"], "equals", "system:serviceaccount:prod:eso")]));
        Assert.Null(Eval("""{"sub":"system:serviceaccount:prod:eso"}""", p));
    }
}

public class KubernetesTrustPolicyTemplateTests
{
    [Fact]
    public void Compile_Valid_ProducesSingleSubCondition()
    {
        Assert.True(KubernetesTrustPolicyTemplate.TryCompile("prod", "my.sa-1", out var doc));
        Assert.Equal(1, doc!.V);
        var c = Assert.Single(doc.Conditions);
        Assert.Equal(["sub"], c.Path);
        Assert.Equal("equals", c.Op);
        Assert.Equal("system:serviceaccount:prod:my.sa-1", c.Value);
    }

    [Theory]
    [InlineData(null, "sa")]
    [InlineData("", "sa")]
    [InlineData("ns", null)]
    [InlineData("ns", "")]
    [InlineData("a:b", "sa")]
    [InlineData("ns", "a:b")]
    [InlineData("NS", "sa")]
    [InlineData("ns", "SA")]
    [InlineData("-ns", "sa")]
    [InlineData("ns-", "sa")]
    [InlineData("n.s", "sa")]
    [InlineData("ns", "sa.")]
    [InlineData("ns", ".sa")]
    [InlineData("ns", "a..b")]
    [InlineData("ns", "-a")]
    [InlineData("nş", "sa")]
    [InlineData("ns", "sа")] // Cyrillic a
    [InlineData("ns", "sa\n")]
    public void Compile_Invalid_Rejected(string? ns, string? sa)
    {
        Assert.False(KubernetesTrustPolicyTemplate.TryCompile(ns, sa, out var doc));
        Assert.Null(doc);
    }

    [Fact]
    public void Compile_LengthLimits()
    {
        Assert.True(KubernetesTrustPolicyTemplate.TryCompile(new string('a', 63), "sa", out _));
        Assert.False(KubernetesTrustPolicyTemplate.TryCompile(new string('a', 64), "sa", out _));
        Assert.True(KubernetesTrustPolicyTemplate.TryCompile("ns", new string('a', 63), out _));
        Assert.False(KubernetesTrustPolicyTemplate.TryCompile("ns", new string('a', 64), out _));
        var longName = string.Join(".", Enumerable.Repeat(new string('a', 50), 5)); // 254 chars
        Assert.False(KubernetesTrustPolicyTemplate.TryCompile("ns", longName, out _));
    }

    [Fact]
    public void SatisfiesInvariants_CompiledDocument_True()
    {
        KubernetesTrustPolicyTemplate.TryCompile("ns", "sa", out var doc);
        Assert.True(KubernetesTrustPolicyTemplate.SatisfiesInvariants(doc!));
    }
}

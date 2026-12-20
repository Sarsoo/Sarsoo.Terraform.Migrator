using Sarsoo.Terraform.Migrator.Core.Addresses;

namespace Sarsoo.Terraform.Migrator.Core.Tests.Addresses;

public sealed class TerraformAddressParserTests
{
    [Theory]
    [InlineData("aws_instance.web")]
    [InlineData("aws_instance.web[0]")]
    [InlineData("aws_instance.web[\"blue\"]")]
    [InlineData("data.aws_ami.ubuntu")]
    [InlineData("module.network.aws_vpc.main")]
    [InlineData("module.network[1].module.subnet[\"a.b\"].data.aws_subnet.private[0]")]
    [InlineData("module.old[\"x\"].aws_instance.web[\"a[b].c\"]")]
    public void Parse_RoundTripsCanonicalAddress(string text)
    {
        var address = TerraformAddressParser.Parse(text);

        Assert.Equal(text, address.ToCanonicalString());
        Assert.Equal(address, TerraformAddressParser.Parse(address.ToCanonicalString()));
    }

    [Fact]
    public void Parse_ProducesTypedComponents()
    {
        var address = TerraformAddressParser.Parse(
            "module.network[0].module.subnet[\"blue\"].data.aws_subnet.private[\"a\"]");

        Assert.Equal(ResourceMode.Data, address.Mode);
        Assert.Equal("aws_subnet", address.Type);
        Assert.Equal("private", address.Name);
        Assert.Equal(InstanceKey.String("a"), address.Key);

        Assert.Collection(
            address.Modules,
            step =>
            {
                Assert.Equal("network", step.Name);
                Assert.Equal(InstanceKey.Integer(0), step.Key);
            },
            step =>
            {
                Assert.Equal("subnet", step.Name);
                Assert.Equal(InstanceKey.String("blue"), step.Key);
            });
    }

    [Fact]
    public void Parse_DecodesEscapedStringKeys()
    {
        var address = TerraformAddressParser.Parse(
            "aws_instance.web[\"a\\\"b\\\\c\\nd\\u0041\"]");

        Assert.Equal("a\"b\\c\ndA", address.Key.StringValue);
        Assert.Equal(
            "aws_instance.web[\"a\\\"b\\\\c\\ndA\"]",
            address.ToCanonicalString());
    }

    [Fact]
    public void Keys_IntegerZeroAndStringZeroAreDifferent()
    {
        var countKey = TerraformAddressParser.Parse("aws_instance.web[0]");
        var forEachKey = TerraformAddressParser.Parse("aws_instance.web[\"0\"]");

        Assert.NotEqual(countKey, forEachKey);
        Assert.NotEqual(countKey.Key, forEachKey.Key);
        Assert.Equal(InstanceKeyKind.Integer, countKey.Key.Kind);
        Assert.Equal(InstanceKeyKind.String, forEachKey.Key.Kind);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("aws_instance")]
    [InlineData("aws_instance.")]
    [InlineData(".aws_instance.web")]
    [InlineData("aws_instance.web.")]
    [InlineData("module.a")]
    [InlineData("module.a.aws_instance.web.")]
    [InlineData("aws_instance.web[]")]
    [InlineData("aws_instance.web[-1]")]
    [InlineData("aws_instance.web[1.5]")]
    [InlineData("aws_instance.web[\"unterminated]")]
    [InlineData("aws_instance.web[\"bad\\q\"]")]
    [InlineData("aws_instance.web[0] trailing")]
    public void Parse_RejectsMalformedAddress(string text)
    {
        Assert.Throws<FormatException>(() => TerraformAddressParser.Parse(text));
    }
}

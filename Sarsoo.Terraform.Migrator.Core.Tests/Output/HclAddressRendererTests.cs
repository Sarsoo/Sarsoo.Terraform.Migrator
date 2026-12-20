using Sarsoo.Terraform.Migrator.Core.Addresses;
using Sarsoo.Terraform.Migrator.Core.Output;

namespace Sarsoo.Terraform.Migrator.Core.Tests.Output;

public sealed class HclAddressRendererTests
{
    [Theory]
    [InlineData("aws_instance.web", "aws_instance.web")]
    [InlineData("aws_instance.web[0]", "aws_instance.web[0]")]
    [InlineData("aws_instance.web[\"0\"]", "aws_instance.web[\"0\"]")]
    [InlineData("data.aws_ami.ubuntu[2]", "data.aws_ami.ubuntu[2]")]
    [InlineData(
        "module.network[1].module.subnet[\"a.b\"].data.aws_subnet.private[0]",
        "module.network[1].module.subnet[\"a.b\"].data.aws_subnet.private[0]")]
    public void Render_PreservesAddressStructure(string canonical, string expected)
    {
        Assert.Equal(expected, HclAddressRenderer.Render(Parse(canonical)));
    }

    [Fact]
    public void Render_EscapesHclTemplateSequencesAndControlCharacters()
    {
        var address = new TerraformAddress(
            [new ModuleStep("app", InstanceKey.String("cost${env}"))],
            ResourceMode.Managed,
            "aws_instance",
            "web",
            InstanceKey.String("a\"b\\c\nd\te\b\ff%{x}"));

        var rendered = HclAddressRenderer.Render(address);

        Assert.Equal(
            "module.app[\"cost$${env}\"].aws_instance.web"
            + "[\"a\\\"b\\\\c\\nd\\te\\u0008\\u000cf%%{x}\"]",
            rendered);
    }

    [Fact]
    public void Render_EscapesLiteralTemplateEscapePrefix()
    {
        var address = new TerraformAddress(
            [],
            ResourceMode.Managed,
            "aws_instance",
            "web",
            InstanceKey.String("$${}%%{}"));

        Assert.Equal(
            "aws_instance.web[\"$$${}%%%{}\"]",
            HclAddressRenderer.Render(address));
    }

    [Theory]
    [InlineData("aws+instance", "web")]
    [InlineData("aws_instance", "1web")]
    [InlineData("aws_instance", "bad/name")]
    public void Render_RejectsComponentThatIsNotAnHclIdentifier(
        string type,
        string name)
    {
        var address = new TerraformAddress([], ResourceMode.Managed, type, name);

        var exception = Assert.Throws<FormatException>(() => HclAddressRenderer.Render(address));

        Assert.Contains("not a valid HCL identifier", exception.Message);
    }

    [Fact]
    public void Render_RejectsModuleNameThatIsNotAnHclIdentifier()
    {
        var address = new TerraformAddress(
            [new ModuleStep("bad+module")],
            ResourceMode.Managed,
            "aws_instance",
            "web");

        var exception = Assert.Throws<FormatException>(() => HclAddressRenderer.Render(address));

        Assert.Contains("module call name 'bad+module'", exception.Message);
    }

    [Fact]
    public void Render_RejectsUnpairedSurrogateInStringKey()
    {
        var address = new TerraformAddress(
            [],
            ResourceMode.Managed,
            "aws_instance",
            "web",
            InstanceKey.String("bad\uD800key"));

        var exception = Assert.Throws<FormatException>(() => HclAddressRenderer.Render(address));

        Assert.Contains("unpaired UTF-16 high surrogate", exception.Message);
    }

    private static TerraformAddress Parse(string text)
    {
        return TerraformAddressParser.Parse(text);
    }
}

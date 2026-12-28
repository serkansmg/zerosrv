using System.Globalization;
using Bunit;
using SMG.BlazorComponents;

namespace ZeroSrv.Tests;

public class FileDropTests : BunitContext
{
    [Fact]
    public void Shows_the_chosen_file_and_passes_form_attributes_on()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("en");
        var drop = Render<SmgFileDrop>(p => p.Add(x => x.Hint, "A .zsb file").AddUnmatched("name", "file").AddUnmatched("required", true));
        Assert.True(drop.Find("input[type=file][name=file]").HasAttribute("required"));
        Assert.Contains("A .zsb file", drop.Markup);

        drop.Find("input").Change(@"C:\fakepath\yedek.zsb");
        Assert.Equal("yedek.zsb", drop.Find("strong").TextContent);

        drop.Find("input").Change("");
        Assert.Contains("A .zsb file", drop.Markup);
    }
}

using System.Xml.Linq;
using Snow.Content.Install;
using Xunit;

namespace Snow.Core.Tests;

public class LocaleFilterTests
{
    private static readonly LocaleFilter Includes = LocaleFilter.Parse(XDocument.Parse("""
        <DiPManifest><runtime/><localeFilters>
          <includes locale="en_US"><include>/Data/Win32/Loc/en*.*</include><include>/Support/eula/en_US_eula.rtf</include></includes>
          <includes locale="de_DE"><include>/Data/Win32/Loc/de*.*</include><include>/Support/eula/de_DE_eula.rtf</include></includes>
        </localeFilters></DiPManifest>
        """));

    private static readonly LocaleFilter Excludes = LocaleFilter.Parse(XDocument.Parse("""
        <game><metadata>
          <localeInfo locale="en_US"><exclude>/Data/Win32/Loc/de.sb</exclude><exclude>/GDFBinary_de_DE_64.dll</exclude></localeInfo>
          <localeInfo locale="de_DE"><exclude>/Data/Win32/Loc/en.sb</exclude><exclude>/GDFBinary_en_US_64.dll</exclude></localeInfo>
        </metadata></game>
        """));

    private static readonly string[] English = { "en_US" };
    private static readonly string[] Both = { "en_US", "de_DE" };

    [Theory]
    [InlineData("Data/Win32/Loc/en.sb", true)]
    [InlineData("Data/Win32/Loc/en_CommonVO.toc", true)]
    [InlineData("Data/Win32/Loc/de.sb", false)]
    [InlineData("data/win32/loc/DE_MpVO.sb", false)]
    [InlineData("Support/eula/de_DE_eula.rtf", false)]
    [InlineData("Data/Win32/Levels/MP_Siege.sb", true)]
    [InlineData("bf4.exe", true)]
    public void IncludesKeepSharedAndTheChosenLanguage(string path, bool kept) => Assert.Equal(kept, Includes.Keep(path, English));

    [Fact]
    public void IncludesKeepBothChosen()
    {
        Assert.True(Includes.Keep("Data/Win32/Loc/de.sb", Both));
        Assert.True(Includes.Keep("Data/Win32/Loc/en.sb", Both));
    }

    [Theory]
    [InlineData("Data/Win32/Loc/en.sb", true)]
    [InlineData("Data/Win32/Loc/de.sb", false)]
    [InlineData("GDFBinary_de_DE_64.dll", false)]
    [InlineData("Data/Win32/Levels/MP_001.sb", true)]
    public void ExcludesLeaveOutWhatTheLanguageExcludes(string path, bool kept) => Assert.Equal(kept, Excludes.Keep(path, English));

    [Fact]
    public void ExcludesKeepWhatAnyChosenLanguageNeeds() => Assert.True(Excludes.Keep("Data/Win32/Loc/de.sb", Both));

    [Fact]
    public void LanguageFilesAreKnown()
    {
        Assert.True(Includes.IsLanguageFile("Data/Win32/Loc/de.sb"));
        Assert.False(Includes.IsLanguageFile("bf4.exe"));
        Assert.True(Excludes.IsLanguageFile("GDFBinary_en_US_64.dll"));
        Assert.False(Excludes.IsLanguageFile("bf3.exe"));
    }

    [Fact]
    public void NoFiltersMeansEverything()
    {
        var none = LocaleFilter.Parse(XDocument.Parse("<DiPManifest><runtime/></DiPManifest>"));
        Assert.False(none.CanFilter);
        Assert.True(none.Keep("Data/Win32/Loc/de.sb", English));
    }

    [Fact]
    public void KnowsItsLocales() => Assert.Equal(Both.Order(), Includes.Locales.Order());
}

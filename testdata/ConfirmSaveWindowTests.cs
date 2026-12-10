using System.Windows.Input;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class ConfirmSaveWindowTests
{
    [Fact]
    public void ChoiceForAltKey_MapsButtons()
    {
        Assert.Equal(ConfirmSaveChoice.Save, ConfirmSaveWindow.ChoiceForAltKey(Key.O));
        Assert.Equal(ConfirmSaveChoice.Discard, ConfirmSaveWindow.ChoiceForAltKey(Key.N));
        Assert.Equal(ConfirmSaveChoice.Cancel, ConfirmSaveWindow.ChoiceForAltKey(Key.C));
        Assert.Equal(ConfirmSaveChoice.SaveAll, ConfirmSaveWindow.ChoiceForAltKey(Key.S));
        Assert.Equal(ConfirmSaveChoice.DiscardAll, ConfirmSaveWindow.ChoiceForAltKey(Key.D));
        Assert.Null(ConfirmSaveWindow.ChoiceForAltKey(Key.A));
    }

    [Fact]
    public void BatchButtons_HaveAccessKeysInBothLanguages()
    {
        var previous = UiStrings.Language;
        try
        {
            UiStrings.SetLanguage(UiLanguage.Japanese);
            Assert.Equal("_No", UiStrings.ButtonNoMnemonic);
            Assert.Contains("(_S)", UiStrings.ButtonSaveAllAndClose, StringComparison.Ordinal);
            Assert.Contains("(_D)", UiStrings.ButtonDiscardAllAndClose, StringComparison.Ordinal);
            Assert.Contains("(_S)", UiStrings.ButtonSaveAll, StringComparison.Ordinal);
            Assert.Contains("(_D)", UiStrings.ButtonDiscardAll, StringComparison.Ordinal);

            UiStrings.SetLanguage(UiLanguage.English);
            Assert.Equal("_No", UiStrings.ButtonNoMnemonic);
            Assert.StartsWith("_Save", UiStrings.ButtonSaveAllAndClose, StringComparison.Ordinal);
            Assert.Contains("(_D)", UiStrings.ButtonDiscardAllAndClose, StringComparison.Ordinal);
            Assert.StartsWith("_Save", UiStrings.ButtonSaveAll, StringComparison.Ordinal);
            Assert.StartsWith("_Discard", UiStrings.ButtonDiscardAll, StringComparison.Ordinal);
        }
        finally
        {
            UiStrings.SetLanguage(previous);
        }
    }
}

// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kopru.App.Controls;
using Kopru.App.ViewModels;
using Kopru.App.Views;
using Kopru.Core.Localization;

namespace Kopru.App.Tests;

// The live card without live numbers (no controller, waiting for it, the virtual controller off, on the cable alone) has air
// around its block: no title over it, the chain at least 8 under the card's top, the state's title at least 12 under the
// chain's labels, under it the paragraph's last sentence in at most two lines (the tooltip has the whole paragraph), and at
// least 16 from it to the Sound part's hairline. At 960x640 and 1100x700, in Turkish, English and the pseudo-locale. With KOPRU_NOTLIVE_RENDER_DIR
// set, each is saved as notlive-{state}-{w}x{h}-{lang}.png.
public sealed class OverviewNotLiveTests
{
	public static readonly string[] States = ["not-connected", "waiting", "virtual-off", "cable-only"];

	[AvaloniaFact]
	public void NotLiveBlock_HasRoom_AtTheSmallSizes()
	{
		string? dir = Environment.GetEnvironmentVariable("KOPRU_NOTLIVE_RENDER_DIR") is { Length: > 0 } d ? d : null;
		Language? before = Localizer.Chosen;
		try
		{
			foreach ((Language language, string code) in new[] { (Language.Turkish, "tr"), (Language.English, "en"), (Language.Pseudo, Language.Pseudo.Code) })
			{
				Localizer.Chosen = language;
				foreach (string state in States)
				{
					foreach ((double w, double h) in new[] { (960.0, 640.0), (1100.0, 700.0) })
					{
						(MainWindowViewModel vm, MainWindow window, FakeControllerService fake) = UiShotsRenderTests.OpenOverview(state, w, h, code);
						Localizer.Chosen = language;
						Settle();
						string at = $"{state} {code} {w}x{h}";
						Check(window, at);
						if (dir != null)
						{
							Directory.CreateDirectory(dir);
							using var frame = window.CaptureRenderedFrame();
							frame!.Save(Path.Combine(dir, $"notlive-{state}-{w}x{h}-{code}.png"));
						}
						window.Close();
						fake.Dispose();
					}
				}
			}
		}
		finally
		{
			Localizer.Chosen = before;
		}
	}

	// The card's line is the paragraph's last sentence (Latin and CJK full stops; a colon or a stop inside a word does not end
	// one); a single sentence stays whole.
	[Fact]
	public void StateLine_IsTheLastSentence()
	{
		Assert.Equal("Turn it on with the ø button: it connects by itself.", OverviewViewModel.LastSentence("It is on and waiting. Turn it on with the ø button: it connects by itself."));
		Assert.Equal("Bluetooth geri gelince kendiliğinden yeniden başlar.", OverviewViewModel.LastSentence("Bağlantı koptu; oyunlar kabloyu görüyor. Bluetooth geri gelince kendiliğinden yeniden başlar. "));
		Assert.Equal("Bluetooth 恢复后，虚拟手柄会自动启动。", OverviewViewModel.LastSentence("Bluetooth 连接已断开，游戏会直接识别有线手柄。Bluetooth 恢复后，虚拟手柄会自动启动。"));
		Assert.Equal("Once it connects, version 0.2 starts.", OverviewViewModel.LastSentence("Once it connects, version 0.2 starts."));
		Assert.Equal(string.Empty, OverviewViewModel.LastSentence(string.Empty));
		Assert.Equal("Ît śţåŕţś. ~~~~ ~~~~]", OverviewViewModel.LastSentence("[Ît ŵåîţś. Ît śţåŕţś. ~~~~ ~~~~]"));
	}

	private static void Check(MainWindow window, string at)
	{
		Border live = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "LiveCard");
		Grid block = live.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "LiveState");
		Assert.True(block.IsEffectivelyVisible, $"{at}: no state block");
		ChainDiagram chain = block.GetVisualDescendants().OfType<ChainDiagram>().Single();
		TextBlock heading = block.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "StateHeading");
		TextBlock text = block.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "StateText");
		Border sound = live.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SoundSection");
		Thickness pad = live.Padding + live.BorderThickness;

		// No title over the block (the live state has none either).
		Assert.DoesNotContain(block.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Classes.Contains("h2") && t != heading);
		Rect chainBox = Rect(chain, live), headingBox = Rect(heading, live), textBox = Rect(text, live);
		double hairline = Rect(sound, live).Top;
		Assert.True(chainBox.Top - pad.Top >= 8 - 0.5, $"{at}: the chain is {chainBox.Top - pad.Top:0.#} under the card's top");
		Assert.True(chain.Bounds.Height + 0.5 >= chain.DesiredSize.Height, $"{at}: the chain is squeezed");
		Assert.True(headingBox.Top - chainBox.Bottom >= 12 - 0.5, $"{at}: the title is {headingBox.Top - chainBox.Bottom:0.#} under the chain");
		Assert.True(textBox.Top >= headingBox.Bottom - 0.5, $"{at}: the paragraph runs into the title");
		Assert.True(hairline - textBox.Bottom >= 16 - 0.5, $"{at}: the paragraph ends {hairline - textBox.Bottom:0.#} over the Sound part");
		// The paragraph's last sentence, two lines at most; the whole paragraph in its tooltip; the title whole in the shipped
		// languages.
		var vm = (MainWindowViewModel)window.DataContext!;
		Assert.InRange(text.TextLayout.TextLines.Count, 1, 2);
		Assert.Equal(vm.Overview.StateText, ToolTip.GetTip(text));
		Assert.EndsWith(text.Text!, vm.Overview.StateText.TrimEnd());
		if (!PseudoLocale.IsPseudo(Localizer.Current.Code))
		{
			Assert.False(heading.TextLayout.TextLines.Any(l => l.HasCollapsed), $"{at}: \"{heading.Text}\" is cut");
		}
		Assert.True(textBox.Right <= live.Bounds.Width - pad.Right + 0.5 && headingBox.Right <= live.Bounds.Width - pad.Right + 0.5, $"{at}: a text leaves the card");
	}

	private static Rect Rect(Visual c, Visual to) => new(c.TranslatePoint(default, to)!.Value, c.Bounds.Size);

	private static void Settle()
	{
		for (int i = 0; i < 3; i++)
		{
			Dispatcher.UIThread.RunJobs();
			AvaloniaHeadlessPlatform.ForceRenderTimerTick();
		}
	}
}

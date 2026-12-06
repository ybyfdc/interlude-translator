using System.Windows;
using Translumo.Utils;

namespace Translumo.MVVM.Models;

public class DisplayAlignment : BindableBase
{
	private TextAlignment _textAlignment;

	private string _displayText;

	public TextAlignment TextAlignment
	{
		get
		{
			return _textAlignment;
		}
		set
		{
			SetProperty(ref _textAlignment, value, "TextAlignment");
		}
	}

	public string DisplayText
	{
		get
		{
			return _displayText;
		}
		set
		{
			SetProperty(ref _displayText, value, "DisplayText");
		}
	}

	public DisplayAlignment(TextAlignment textAlignment, string displayText)
	{
		TextAlignment = textAlignment;
		DisplayText = displayText;
	}
}

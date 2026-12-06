using Translumo.Infrastructure.Language;
using Translumo.Utils;

namespace Translumo.MVVM.Models;

public class DisplayLanguage : BindableBase
{
	private LanguageDescriptor _languageDescriptor;

	private string _displayName;

	public LanguageDescriptor LanguageDescriptor
	{
		get
		{
			return _languageDescriptor;
		}
		set
		{
			SetProperty(ref _languageDescriptor, value, "LanguageDescriptor");
		}
	}

	public string DisplayName
	{
		get
		{
			return _displayName;
		}
		set
		{
			SetProperty(ref _displayName, value, "DisplayName");
		}
	}

	public DisplayLanguage(LanguageDescriptor languageDescriptor, string displayName)
	{
		LanguageDescriptor = languageDescriptor;
		DisplayName = displayName;
	}
}

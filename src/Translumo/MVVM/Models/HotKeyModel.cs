using Translumo.HotKeys;
using Translumo.Utils;

namespace Translumo.MVVM.Models;

public class HotKeyModel : BindableBase
{
	private HotKeyInfo _hotKey;

	private GamepadHotKeyInfo _gamepadHotKey;

	private string _description;

	public HotKeyInfo HotKey
	{
		get
		{
			return _hotKey;
		}
		set
		{
			SetProperty(ref _hotKey, value, "HotKey");
		}
	}

	public GamepadHotKeyInfo GamepadHotKey
	{
		get
		{
			return _gamepadHotKey;
		}
		set
		{
			SetProperty(ref _gamepadHotKey, value, "GamepadHotKey");
		}
	}

	public string Description
	{
		get
		{
			return _description;
		}
		set
		{
			SetProperty(ref _description, value, "Description");
		}
	}

	public string ConfigurationPropertyName { get; }

	public string GamepadConfigurationPropertyName { get; }

	public HotKeyModel(HotKeyInfo hotKey, GamepadHotKeyInfo gamepadHotKey, string configurationName, string gamepadConfigurationPropertyName, string description)
	{
		_hotKey = hotKey;
		_description = description;
		_gamepadHotKey = gamepadHotKey;
		GamepadConfigurationPropertyName = gamepadConfigurationPropertyName;
		ConfigurationPropertyName = configurationName;
	}
}

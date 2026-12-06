using System;
using System.Drawing;
using Translumo.Configuration;
using Translumo.Infrastructure;
using Translumo.Processing;

namespace Translumo.MVVM.Models;

public class ChatWindowModel
{
	private const int CHAT_MAX_ITEMS = 50;

	private const int CHAT_ITEMS_BUFFER = 20;

	private int _chatItemsCount;

	private readonly IProcessingService _translationProcessingService;

	public ChatWindowConfiguration Configuration { get; set; }

	public ScreenCaptureConfiguration CaptureConfiguration { get; set; }

	public bool TranslationIsRunning => _translationProcessingService.IsStarted;

	public event EventHandler<ChatItemAddedEventArgs> ChatItemAdded;

	public event EventHandler<ChatFirstItemsRemovedEventArgs> ChatFirstItemsRemoved;

	public event Action<SnapshotState> SnapshotStateChanged;

	public ChatWindowModel(ChatWindowConfiguration configuration, ScreenCaptureConfiguration captureConfiguration, IProcessingService translationProcessingService)
	{
		Configuration = configuration;
		CaptureConfiguration = captureConfiguration;
		_translationProcessingService = translationProcessingService;
		translationProcessingService.StateChanged += (SnapshotState state) =>
		{
			SnapshotStateChanged?.Invoke(state);
		};
		_chatItemsCount = 0;
	}

	public void AddChatItem(string text, TextTypes textType)
	{
		ChatItemAdded?.Invoke(this, new ChatItemAddedEventArgs(text, textType));
		_chatItemsCount++;
		if (50 < _chatItemsCount)
		{
			RemoveFirstChatItems(_chatItemsCount - 50 + 20);
		}
	}

	public void ClearAllChatItems()
	{
		RemoveFirstChatItems(_chatItemsCount);
	}

	public void RemoveFirstChatItems(int count)
	{
		_chatItemsCount -= count;
		ChatFirstItemsRemoved?.Invoke(this, new ChatFirstItemsRemovedEventArgs(count));
	}

	public void StartTranslation()
	{
		if (!TranslationIsRunning)
		{
			ClearAllChatItems();
			_translationProcessingService.StartProcessing();
		}
	}

	public void OnceTranslation(RectangleF captureArea, nint sourceWindow = 0)
	{
		_translationProcessingService.ProcessOnce(captureArea, sourceWindow);
	}

	public void EndTranslation()
	{
		_translationProcessingService.StopProcessing();
	}
}

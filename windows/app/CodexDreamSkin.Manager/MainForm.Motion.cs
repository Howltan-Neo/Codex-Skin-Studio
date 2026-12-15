using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CodexDreamSkin.Manager;

internal sealed partial class MainForm
{
  private readonly ActionButton _motionButton = new(ActionGlyph.Play);
  private readonly System.Windows.Forms.Timer _deactivatePreview = new() { Interval = 3500 };
  private CancellationTokenSource? _inspecting;
  private bool _hasSceneFrame, _videoHeld, _inactivePreview;

  private bool IsVideoSelection => _gallerySelection is { ScenePath: null, ApplyMode: "video" or "reference" } ||
    _gallerySelection is null && _localLibraryButton.StudioSelected && _selectedWallpaper?.Kind == WallpaperKind.Video;

  private void RefreshMotionButton()
  {
    if (_disposed || _motionButton.Parent is null) return;
    bool video = IsVideoSelection;
    var visible = video || _gallerySelection is { ScenePath: not null, CanApply: true };
    _motionButton.Visible = visible;
    if (!visible) return;
    bool playing = video ? !_videoHeld : _inspecting is not null;
    bool loading = !video && playing && !_hasSceneFrame;
    string label = loading ? "取消载入" : playing ? (video ? "暂停预览" : "停止试播") :
      video ? "继续预览" : "试播场景";
    _motionButton.Enabled = !_busy && !_galleryApplying;
    _motionButton.Glyph = loading ? ActionGlyph.Refresh : playing ? ActionGlyph.Pause : ActionGlyph.Play;
    if (_motionButton.Text == label) return;
    _motionButton.Text = label;
    _motionButton.AccessibleName = label;
    _toolTip.SetToolTip(_motionButton, label + " · 只影响 Studio 预览");
  }

  private void StopSceneInspection()
  {
    if (_inspecting is not { } session) return;
    _inspecting = null;
    session.Cancel();
    if (_disposed) return;
    _rotation.SetScenePreviewActive(false);
    if (_gallerySelection?.ScenePath is not null)
      _selectionMeta.Text = _hasSceneFrame ? "实时场景 · 画面已定格" : _sceneStillReady ? "实时场景 · 原画预览" : "实时场景 · 正在读取原画…";
    RefreshMotionButton();
  }

  private void ResetMotion()
  {
    CancelStill();
    StopSceneInspection();
    _hasSceneFrame = _videoHeld = _sceneStillReady = false;
    if (!_disposed) _preview.HoldVideo(_inactivePreview);
  }

  private async Task ToggleMotionAsync()
  {
    if (_disposed || _galleryApplying || _busy || _previewSuspended) return;
    if (IsVideoSelection)
    {
      _videoHeld = !_videoHeld;
      _preview.HoldVideo(_inactivePreview || _videoHeld);
      RefreshMotionButton();
      return;
    }
    if (_inspecting is not null) { StopSceneInspection(); return; }
    if (_selectionLoad is null || _gallerySelection is not { ScenePath: not null } item) return;

    var selection = _selectionLoad.Token;
    CancelStill();
    using var session = CancellationTokenSource.CreateLinkedTokenSource(selection);
    _inspecting = session;
    _rotation.SetScenePreviewActive(true);
    _selectionMeta.Text = "正在加载场景…";
    _hasSceneFrame = false;
    RefreshMotionButton();
    var token = session.Token;
    int edge = _editingCrop || _focusPreview ? 1280 : Math.Clamp(_previewSlot.Width * 3 / 2, 640, 960);
    var dispatcher = Dispatcher.CurrentDispatcher;
    WriteableBitmap? surface = null;
    try
    {
      await _service.InspectSceneAsync(item, edge, frame => dispatcher.InvokeAsync(() =>
      {
        if (token.IsCancellationRequested || _disposed || _previewSuspended) return;
        if (_preview.PickingColor && surface is not null) return;
        bool first = surface is null;
        surface = frame.Present(surface);
        if (!first) return;
        _previewGeneration++;
        _hasSceneFrame = true;
        _sceneStillReady = true;
        _refreshStudioSettings?.Invoke();
        _selectionMeta.Text = "实时场景 · 试播中";
        _preview.ShowImage(surface, () =>
        {
          if (selection.IsCancellationRequested) return;
          _hasSceneFrame = false;
          _selectionMeta.Text = "实时场景 · 正在读取原画…";
          _ = RestoreGalleryImageAsync(item, selection);
        });
        RefreshMotionButton();
      }, DispatcherPriority.Background, token).Task, token);
    }
    catch (Exception) when (token.IsCancellationRequested) { }
    catch (Exception)
    {
      if (ReferenceEquals(_inspecting, session) && !_disposed)
        ShowMessage(_hasSceneFrame ? "试播已停止，保留最后一帧。" : "无法试播此场景，已保留封面。", true);
    }
    finally
    {
      if (ReferenceEquals(_inspecting, session)) StopSceneInspection();
      if (!_disposed && !selection.IsCancellationRequested && !_sceneStillReady && _inspecting is null &&
          _gallerySelection?.Id == item.Id && _stillLoad is null)
        _ = RestoreGalleryImageAsync(item, selection);
    }
  }
}

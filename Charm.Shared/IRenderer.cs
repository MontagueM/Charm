using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;
using Arithmic;
using Tiger;
using Tiger.Schema.Activity;
using Tiger.Schema.Entity;
using Tiger.Schema.Investment;

namespace Charm.Shared;

public delegate void ActionRef<T>(ref T value);

public interface IRenderer
{
    public static Assembly? CharmRenderer = null;

    //void Initialize();
    //void Start();
    //void Stop();
    void Destroy(bool fullyDestroy = false);

    void LoadStatic(FileHash hash);
    void LoadEntity(Entity entity, Dictionary<uint, uint>? state = null);
    void LoadInvestmentItem(InventoryItem item);
    void LoadInvestmentItems(IEnumerable<InventoryItem> items);

    void LoadCinematic(Cinematic cinematic);
    void StopCinematic();
    bool CinematicPlaying { get; set; }

    double CinematicTime { get; set; }
    double CinematicDuration { get; }
    void RequestThumbnail(FileHash hash, TfxFeatureRenderer type, CancellationToken token, Action<BitmapSource> onComplete, Dictionary<uint, uint>? state = null);

    private static readonly object _lock = new();
    static HashSet<IRenderer> ActiveRenderers { get; } = new HashSet<IRenderer>();

    public static IRenderer CreateRenderer([CallerMemberName] string callerMethodName = "")
    {
        if (!CanUseRenderer())
            throw new InvalidOperationException("Tried to create renderer when it is not available. This should never happen.");

        Type renderer = CharmRenderer.GetType("Charm.Renderer.RendererViewport");
        var irenderer = Activator.CreateInstance(renderer) as IRenderer;
        RegisterRenderer(irenderer, callerMethodName);

        return irenderer;
    }

    /// <summary>
    /// MUST be called after creating any IRenderer
    /// </summary>
    /// <param name="renderer"></param>
    static void RegisterRenderer(IRenderer renderer, [CallerMemberName] string callerMethodName = "")
    {
        ActiveRenderers.Add(renderer);
        Log.Debug($"Registered Renderer from {callerMethodName}");
    }

    static void UnregisterRenderer(IRenderer renderer)
    {
        lock (_lock)
        {
            ActiveRenderers.Remove(renderer);
            renderer.Destroy(ActiveRenderers.Count == 0);
            //Log.Debug($"Unregistered Renderer");
        }
    }

    // Gotta load the renderer via reflection to avoid circular dependencies since it depends on Charm for styles
    public static void IsRendererDllAvailable()
    {
        string dllPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Charm.Renderer.dll");
        if (File.Exists(dllPath))
            CharmRenderer = Assembly.LoadFrom(dllPath);
        else
            return;

        Log.Info("Loaded Charm.Renderer");
    }

    public static bool CanUseRenderer()
    {
        return ConfigSubsystem.Get().GetCustomRenderer()
            && CharmRenderer is not null;
    }

    public static bool CanUseFullRenderer()
    {
        return Strategy.IsLatest() && CanUseRenderer();
    }
}

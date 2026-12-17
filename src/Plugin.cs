using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.OriginalTitle;

public class Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
    : BasePlugin<BasePluginConfiguration>(applicationPaths, xmlSerializer)
{
    public override string Name => "Original Title";

    public override Guid Id => new("301c213d-4e85-4022-b395-43b0a743db84");

    public override string Description => "Titre affiché = titre original, ou titre anglais TMDb quand l'original n'est pas en alphabet latin.";
}

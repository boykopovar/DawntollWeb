using Dawntoll.Signaling;

namespace Dawntoll.Web.Signaling;

public sealed record SiteConnection(ServerMode Mode)
{
    public bool Hosted => Mode != ServerMode.Static;
    public bool PublicCrews => Mode == ServerMode.Game;
}

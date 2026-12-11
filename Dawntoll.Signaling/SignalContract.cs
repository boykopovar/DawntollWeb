using System.Security.Cryptography;
using System.Text;

namespace Dawntoll.Signaling;

public interface ICrewClient
{
    Task GuestJoined(Guid peer, int name);
    Task OfferReceived(string offer);
    Task AnswerReceived(Guid peer, string answer);
    Task Accepted();
    Task Rejected(string code);
    Task GuestLeft(Guid peer);
}

public sealed record PublicCrew(string Room, Guid Crew, int Captain, int[] Members, int Capacity, bool Open);

public interface ICrewHub
{
    Task<bool> HasResources();
    Task PublishCrew(Guid crew, int captain, int[] members, int capacity, bool open);
    Task RegisterHost(string key);
    Task JoinRoom(string room, int name);
    Task Offer(Guid peer, string offer);
    Task Answer(string answer);
    Task Accept(Guid peer);
    Task Reject(Guid peer, string code);
}

public static class RoomKey
{
    public static string PublicId(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
}

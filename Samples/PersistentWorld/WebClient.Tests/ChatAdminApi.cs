namespace WebClient.Tests;

/// <summary>
/// A world's recent chat, as the game's admin API returns it with the rest of the world's details (<see cref="AdminApi.GetWorldAsync"/>,
/// <c>Backend/Server/AdminApi/Controllers/WorldController.Page.cs</c>).
/// It is behind the chat card on the dashboard's world page.
/// </summary>
internal static class ChatAdminApi
{
    /// <summary>
    /// One chat message: either a player's, or a line that the world adds itself (<see cref="IsSystemLine"/>), which has no sender.
    /// </summary>
    public sealed record Message(int Id, string? SenderId, string? SenderName, string Text, DateTime SentAt, bool IsSystemLine);

    /// <summary>A world's recent chat: how many recent messages the world keeps, and the messages, oldest first.</summary>
    public sealed record Chat(int RecentMessages, List<Message> Messages);
}

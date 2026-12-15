using Metaplay.Core.InGameMail;

namespace WebClient.Components.Mail;

/// <summary>
/// Counts the mails in the player's inbox that the player hasn't read yet (the SDK's <see cref="PlayerMailItem.IsRead"/>), whether or
/// not they have attachments.
/// In a clearing, the "Leave clearing" button shows the count as a badge, because mail is shown only at home.
/// The home screen marks each mail as read when it shows it (<c>HomeMailView</c>), so the count is of the mail that has arrived since
/// the player was last home.
/// <para>
/// <see cref="Update"/> counts again only when a mail has arrived, been read or been deleted (<see cref="InboxSnapshot"/>).
/// So an unchanged inbox costs no allocations, and a view can call it on every frame.
/// </para>
/// </summary>
public sealed class UnreadMail
{
    /// <summary>How many of the mails the player hasn't read yet.</summary>
    public int Count { get; private set; }

    /// <summary>The inbox as it was last counted, with whether each mail had been read.</summary>
    readonly InboxSnapshot _counted = new InboxSnapshot(mail => mail.IsRead);

    /// <summary>
    /// Brings <see cref="Count"/> up to date with <paramref name="inbox"/>.
    /// Returns whether the inbox has changed since the last call, meaning that a mail has arrived, been read or been deleted.
    /// </summary>
    public bool Update(List<PlayerMailItem> inbox)
    {
        if (!_counted.Update(inbox))
            return false;

        int count = 0;
        foreach (PlayerMailItem mail in inbox)
        {
            if (!mail.IsRead)
                count++;
        }
        Count = count;
        return true;
    }
}

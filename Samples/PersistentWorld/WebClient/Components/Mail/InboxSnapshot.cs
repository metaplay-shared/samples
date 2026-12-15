using Metaplay.Core;
using Metaplay.Core.InGameMail;

namespace WebClient.Components.Mail;

/// <summary>
/// Tells whether the player's inbox has changed since it was last looked at, without allocating when it hasn't.
/// It remembers each mail's id and one flag of the mail, in the inbox's order, and its user chooses the flag.
/// For example, the home screen's list (<see cref="HomeMail"/>) remembers whether each mail has been claimed, and the count of unread
/// mail (<see cref="UnreadMail"/>) remembers whether each mail has been read.
/// So a view can compare the inbox on every frame, and it allocates only when a mail has arrived, been deleted or had its flag changed.
/// </summary>
public sealed class InboxSnapshot
{
    /// <summary>Returns the flag of a mail that the snapshot remembers.</summary>
    readonly Func<PlayerMailItem, bool> _flag;

    /// <summary>The inbox as it was when it last changed: each mail's id and flag, in the inbox's order.</summary>
    (MetaGuid Id, bool Flag)[] _mails = Array.Empty<(MetaGuid, bool)>();

    /// <param name="flag">Returns the flag of a mail to remember, such as whether it has been read.</param>
    public InboxSnapshot(Func<PlayerMailItem, bool> flag) => _flag = flag;

    /// <summary>
    /// Compares <paramref name="inbox"/> with the inbox as it was when it last changed, and remembers it if it differs.
    /// Returns whether it differs, meaning that a mail has arrived, been deleted or had its flag changed.
    /// </summary>
    public bool Update(List<PlayerMailItem> inbox)
    {
        if (Matches(inbox))
            return false;

        (MetaGuid, bool)[] mails = new (MetaGuid, bool)[inbox.Count];
        for (int index = 0; index < inbox.Count; index++)
            mails[index] = (inbox[index].Id, _flag(inbox[index]));
        _mails = mails;
        return true;
    }

    /// <summary>
    /// Returns whether <paramref name="inbox"/> has the same mails as the snapshot, in the same order, each with the same flag.
    /// </summary>
    bool Matches(List<PlayerMailItem> inbox)
    {
        if (inbox.Count != _mails.Length)
            return false;
        for (int index = 0; index < inbox.Count; index++)
        {
            PlayerMailItem mail = inbox[index];
            if (mail.Id != _mails[index].Id || _flag(mail) != _mails[index].Flag)
                return false;
        }
        return true;
    }
}

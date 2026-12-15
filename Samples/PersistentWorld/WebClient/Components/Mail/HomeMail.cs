using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.InGameMail;
using Metaplay.Core.Localization;
using Metaplay.Core.Rewards;
using WebClient.Components.Items;

namespace WebClient.Components.Mail;

/// <summary>One attachment of a mail, as the home screen shows it: an item type and how many of it.</summary>
/// <param name="ItemId">The item type's id.</param>
/// <param name="Name">The item type's display name in the player's config, or the id if the config doesn't have the type.</param>
/// <param name="Icon">How the item is drawn.</param>
/// <param name="Count">How many items the attachment gives.</param>
public sealed record HomeMailAttachment(string ItemId, string Name, ItemIconRef Icon, int Count);

/// <summary>One mail in the player's inbox, as the home screen shows it (<see cref="HomeMail"/>).</summary>
/// <param name="Id">The mail's id, which the mail actions take.</param>
/// <param name="Title">The mail's title, in the player's language.</param>
/// <param name="Body">The mail's text, in the player's language, or empty for none.</param>
/// <param name="Attachments">What the mail gives when its attachments are claimed.</param>
/// <param name="IsClaimed">Whether the player has claimed the attachments.</param>
/// <param name="HasUnclaimed">
/// Whether the mail has attachments that the player hasn't claimed yet (<see cref="HomeMail.HasUnclaimed"/>).
/// </param>
/// <param name="CanDelete">
/// Whether the player can delete the mail.
/// The SDK lets a mail with attachments be deleted only once they have been claimed (<see cref="MetaInGameMail.MustBeConsumed"/>).
/// </param>
public sealed record HomeMailItem(MetaGuid Id, string Title, string Body, IReadOnlyList<HomeMailAttachment> Attachments, bool IsClaimed, bool HasUnclaimed, bool CanDelete);

/// <summary>
/// The player's in-game mail (<c>PlayerModel.MailInbox</c>) as the home screen lists it: the newest mail first, each with its title,
/// text and attachments, and whether the attachments have been claimed.
/// The names and icons of the attachments come from the player's own config, as the rest of the home screen's do.
/// <para>
/// <see cref="Update"/> compares the list with the inbox on every refresh, and builds a new list only when the inbox, the config or the
/// language has changed, so a refresh with none of them changed costs no allocations and no render.
/// A mail's contents never change once it is in the inbox.
/// Of what the list shows, only whether the attachments have been claimed can change, so whether a mail has been read doesn't build
/// the list again.
/// </para>
/// </summary>
public sealed class HomeMail
{
    /// <summary>The mail to show, the newest first. This is a new list whenever what it shows has changed.</summary>
    public IReadOnlyList<HomeMailItem> Mails { get; private set; } = Array.Empty<HomeMailItem>();

    /// <summary>
    /// How many of the mails have attachments that the player hasn't claimed yet.
    /// The home screen shows the count as "N to claim".
    /// </summary>
    public int NumUnclaimed { get; private set; }

    /// <summary>The inbox as the list was last built from it, with whether each mail had been claimed.</summary>
    readonly InboxSnapshot _shownInbox = new InboxSnapshot(mail => mail.HasBeenConsumed);

    SharedGameConfig? _shownConfig;
    LanguageId?       _shownLanguage;

    /// <summary>
    /// Brings <see cref="Mails"/> up to date with <paramref name="inbox"/>, in <paramref name="language"/>, with the names and icons that
    /// <paramref name="config"/> gives the item types.
    /// Returns whether <see cref="Mails"/> changed.
    /// </summary>
    public bool Update(List<PlayerMailItem> inbox, SharedGameConfig config, LanguageId language)
    {
        bool inboxChanged = _shownInbox.Update(inbox);
        if (!inboxChanged && ReferenceEquals(config, _shownConfig) && language == _shownLanguage)
            return false;

        _shownConfig   = config;
        _shownLanguage = language;
        List<HomeMailItem> mails = new List<HomeMailItem>(inbox.Count);
        int numUnclaimed = 0;
        for (int index = inbox.Count - 1; index >= 0; index--)
        {
            HomeMailItem mail = Describe(inbox[index], config, language);
            mails.Add(mail);
            if (mail.HasUnclaimed)
                numUnclaimed++;
        }
        Mails        = mails;
        NumUnclaimed = numUnclaimed;
        return true;
    }

    /// <summary>Returns whether <paramref name="mail"/> has attachments that the player hasn't claimed yet.</summary>
    public static bool HasUnclaimed(PlayerMailItem mail) => !mail.HasBeenConsumed && mail.Contents.ConsumableRewards.Any();

    static HomeMailItem Describe(PlayerMailItem mail, SharedGameConfig config, LanguageId language)
    {
        // The SDK's simple mail, which the dashboard sends, has a title and a text.
        // Any other kind of mail shows its description, the text that the dashboard shows for it.
        string title = mail.Contents.Description;
        string body  = "";
        if (mail.Contents is SimplePlayerMail simple)
        {
            title = simple.Title.Localize(language) ?? "";
            body  = simple.Body.Localize(language) ?? "";
        }

        List<HomeMailAttachment> attachments = new List<HomeMailAttachment>();
        foreach (MetaPlayerRewardBase reward in mail.Contents.ConsumableRewards)
            attachments.Add(DescribeReward(reward, config));

        bool canDelete = !mail.Contents.MustBeConsumed || mail.HasBeenConsumed;
        return new HomeMailItem(mail.Id, title, body, attachments, mail.HasBeenConsumed, HasUnclaimed(mail), canDelete);
    }

    static HomeMailAttachment DescribeReward(MetaPlayerRewardBase reward, SharedGameConfig config)
    {
        if (reward is RewardItems items)
        {
            ItemInfo? info = items.Item == null ? null : config.Items.GetValueOrDefault(items.Item);
            string    id   = items.Item?.Value ?? "";
            return new HomeMailAttachment(id, info?.DisplayName ?? id, ItemIconRef.Of(info), items.Count);
        }

        // The game has no other kind of reward, so this is only a fallback.
        string name = reward?.GetType().Name ?? "";
        return new HomeMailAttachment(name, name, ItemIconRef.Unknown, 1);
    }
}

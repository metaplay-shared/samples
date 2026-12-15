using Metaplay.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Server.World
{
    /// <summary>
    /// A chat message whose filtering has finished (<see cref="ChatFilterQueue.TakeReady"/>).
    /// <see cref="Filtered"/> is the text to post, or null if the filter refused the message or failed.
    /// <see cref="Error"/> is why the filter failed, or null if it answered.
    /// </summary>
    public readonly record struct FilteredChat(string Text, string Filtered, Exception Error);

    /// <summary>
    /// The chat messages that are waiting for the chat filter (<see cref="IChatFilter"/>).
    /// Sending order is retained per each sender, but not across senders.
    /// <para>
    /// The purpose of this is to keep message ordering per sender
    /// even if an earlier message's filtering completes later than a later message's.
    /// </para>
    /// </summary>
    public sealed class ChatFilterQueue
    {
        readonly Dictionary<EntityId, Queue<(string Text, Task<string> Filtering)>> _bySender = new Dictionary<EntityId, Queue<(string, Task<string>)>>();

        /// <summary>How many messages are waiting, from all senders. Only the tests need this.</summary>
        public int Count => _bySender.Values.Sum(queue => queue.Count);

        /// <summary>Adds a message from <paramref name="sender"/> whose filtering has started.</summary>
        public void Add(EntityId sender, string text, Task<string> filtering)
        {
            if (!_bySender.TryGetValue(sender, out Queue<(string, Task<string>)> queue))
                _bySender[sender] = queue = new Queue<(string, Task<string>)>();
            queue.Enqueue((text, filtering));
        }

        /// <summary>
        /// Removes and returns the messages from <paramref name="sender"/> whose filtering has finished.
        /// To retain sending order, a message whose filtering hasn't finished holds back the messages sent after it.
        /// </summary>
        public List<FilteredChat> TakeReady(EntityId sender)
        {
            List<FilteredChat> ready = new List<FilteredChat>();
            if (!_bySender.TryGetValue(sender, out Queue<(string Text, Task<string> Filtering)> queue))
                return ready;

            while (queue.Count > 0 && queue.Peek().Filtering.IsCompleted)
            {
                (string text, Task<string> filtering) = queue.Dequeue();
                if (filtering.IsCompletedSuccessfully)
                    ready.Add(new FilteredChat(text, filtering.Result, Error: null));
                else
                    ready.Add(new FilteredChat(text, Filtered: null, filtering.Exception?.GetBaseException() ?? new TaskCanceledException(filtering)));
            }
            if (queue.Count == 0)
                _bySender.Remove(sender);
            return ready;
        }
    }
}

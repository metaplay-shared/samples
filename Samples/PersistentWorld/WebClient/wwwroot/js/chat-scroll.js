// Keeps the chat sheet's message list scrolled to its newest message, unless the reader has scrolled up to read back.
// follow() scrolls the list to the bottom and returns a handle:
// - update(), called after new messages are drawn, scrolls to the bottom if the list was at the bottom before they came.
// - dispose() stops listening to the list's scrolling.
// The list publishes whether it is following as its data-following attribute, for tests.

// How close to the bottom, in CSS px, still counts as at the bottom.
const AT_BOTTOM_SLACK = 24;

export function follow(list) {
    let following = true;
    const publish = () => list.setAttribute('data-following', following ? 'true' : 'false');
    const onScroll = () => {
        following = list.scrollTop + list.clientHeight >= list.scrollHeight - AT_BOTTOM_SLACK;
        publish();
    };
    list.addEventListener('scroll', onScroll, { passive: true });
    list.scrollTop = list.scrollHeight;
    publish();
    return {
        update() {
            if (following) list.scrollTop = list.scrollHeight;
        },
        dispose() {
            list.removeEventListener('scroll', onScroll);
        },
    };
}

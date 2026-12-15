# Crops and Clearings documentation

The documentation index is in the project README: [Documentation](../README.md#documentation). If you are new to the
project, start with [`worlds.md`](worlds.md) and [`custody.md`](custody.md).

The docs in this folder are technical: how each system works, why it is built that way, and where its code is.

## Writing documentation

- A doc describes one system: what it does, why it is designed that way, and where its code is. Add a new doc to the
  index in the project [`README.md`](../README.md#documentation).
- Write each fact in one doc only. Other docs link to it.
- Don't be pedantic. A general statement that holds for the cases a reader cares about stands, even if a corner case
  differs: "an errand walks the character to where it needs to be" is fine, although the chat errand doesn't walk. Keep
  an exception only where a developer changing the code would trip over it.
- Name a constant, a config value or a code rather than copying it, because the copy goes out of date without anyone
  noticing. Describe a config value or an option by what it means, without its value or the range it is checked
  against, unless the value is of particular interest.
- Don't explain Metaplay SDK concepts at length. Link to the SDK's documentation, and say what this game does with them
  and why.
- Describe the game as it is. What the sample leaves out, say it leaves out to keep the sample simple, and what a real
  game might do instead.
- Don't include timing measurements, such as how long a build, a test run or a bot run takes.

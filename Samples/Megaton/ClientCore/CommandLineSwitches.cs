// The test project that plays the web client compiles this file too, with nullable annotations on.
#nullable disable

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Game.ClientCore
{
    /// <summary>
    /// The switches of an engine client's command line. A switch is accepted with one dash or two, since engines differ
    /// in which they pass on to the game.
    /// </summary>
    public static class CommandLineSwitches
    {
        /// <summary>
        /// Every switch in <paramref name="args"/> by its name without the dashes, with its value, or null when it has
        /// none. The value is the argument after the switch, unless that is a switch too: a dash and then a letter, so
        /// that a negative number is a value.
        /// </summary>
        public static Dictionary<string, string> Parse(string[] args)
        {
            Dictionary<string, string> switches = new Dictionary<string, string>();
            for (int ndx = 0; ndx < args.Length; ndx++)
            {
                if (!IsSwitch(args[ndx]))
                    continue;
                bool hasValue = ndx + 1 < args.Length && !IsSwitch(args[ndx + 1]);
                switches[args[ndx].TrimStart('-')] = hasValue ? args[ndx + 1] : null;
            }
            return switches;
        }

        /// <summary>
        /// The port number that the switch <paramref name="name"/> in <paramref name="switches"/> gives, such as
        /// <c>--server-port 9339</c>, or null when it is not there. Throws when its value is not a port number.
        /// </summary>
        public static int? ReadPort(Dictionary<string, string> switches, string name)
        {
            if (!switches.TryGetValue(name, out string value))
                return null;
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int port))
                throw new ArgumentException($"{name} takes a port number");
            return port;
        }

        static bool IsSwitch(string arg)
        {
            string name = arg.TrimStart('-');
            return name.Length < arg.Length && name.Length > 0 && char.IsLetter(name[0]);
        }
    }
}

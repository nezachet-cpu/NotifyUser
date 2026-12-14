using System;
using System.Globalization;

namespace NotifyUser
{
    /// <summary>How the window ended (or why the child could not show it).</summary>
    internal enum ChildOutcome
    {
        None = 0,
        Ok = 1,
        Yes = 2,
        Cancel = 3,
        No = 4,
        AutoClose = 5,
        UserClosed = 6,
        SystemClose = 7,
        ConfigSyntaxError = 0x10,
        ConfigValidationError = 0x11,
        UnhandledError = 0x1F
    }

    /// <summary>
    /// Internal child → parent exit code. Never returned to the caller as is:
    /// bits 16..30 hold the 'NU' marker, bits 8..15 flags, bits 0..7 the outcome.
    /// Anything without the marker (crash, kill) is treated as an abnormal exit.
    /// </summary>
    internal static class ChildProtocol
    {
        internal const int Success = 0;
        internal const int Unhandled = 1;
        internal const int DefaultInvalidConfig = 11;

        internal const int Marker = 0x4E550000;
        internal const int MarkerMask = 0x7FFF0000;
        internal const int FlagFileWriteFailed = 0x01;

        internal static int Encode(ChildOutcome outcome, bool fileWriteFailed)
        {
            int flags = fileWriteFailed ? FlagFileWriteFailed : 0;
            return Marker | (flags << 8) | ((int)outcome & 0xFF);
        }

        internal static bool TryDecode(int exitCode, out ChildOutcome outcome, out bool fileWriteFailed)
        {
            outcome = ChildOutcome.None;
            fileWriteFailed = false;
            if (exitCode < 0 || (exitCode & MarkerMask) != Marker)
            {
                return false;
            }

            int value = exitCode & 0xFF;
            if (!Enum.IsDefined(typeof(ChildOutcome), value) || value == 0)
            {
                return false;
            }

            outcome = (ChildOutcome)value;
            fileWriteFailed = ((exitCode >> 8) & FlagFileWriteFailed) != 0;
            return true;
        }

        internal static bool IsButton(ChildOutcome outcome)
        {
            return outcome == ChildOutcome.Ok || outcome == ChildOutcome.Yes ||
                   outcome == ChildOutcome.Cancel || outcome == ChildOutcome.No;
        }

        /// <summary>Button name for the response JSON.</summary>
        internal static string ButtonName(ChildOutcome outcome)
        {
            switch (outcome)
            {
                case ChildOutcome.Ok: return "ok";
                case ChildOutcome.Yes: return "yes";
                case ChildOutcome.Cancel: return "cancel";
                case ChildOutcome.No: return "no";
                default: return null;
            }
        }

        /// <summary>Public exit code for a child outcome.</summary>
        internal static int ToPublic(ChildOutcome outcome, ReturnCodesConfig codes)
        {
            switch (outcome)
            {
                case ChildOutcome.Ok:
                case ChildOutcome.Yes:
                case ChildOutcome.AutoClose:
                case ChildOutcome.SystemClose:
                    return Success;
                case ChildOutcome.Cancel:
                    return codes.Cancel;
                case ChildOutcome.No:
                    return codes.No;
                case ChildOutcome.UserClosed:
                    return codes.UserClosed;
                case ChildOutcome.ConfigSyntaxError:
                    return DefaultInvalidConfig;
                case ChildOutcome.ConfigValidationError:
                    return codes.InvalidConfig;
                default:
                    return Unhandled;
            }
        }

        internal static string Hex(int code)
        {
            return "0x" + code.ToString("X8", CultureInfo.InvariantCulture);
        }
    }
}

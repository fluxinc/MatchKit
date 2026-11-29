using System;
using MatchKit.Core;
using Xunit;

namespace MatchKit.Tests
{
    public class HotkeyAndDiagnosticsTests
    {
        [Fact]
        public void HotkeyParser_WinPlusD_DoesNotCorruptVirtualKeyCode()
        {
            HotkeyBinding binding = HotkeyParser.Parse("Win+D");

            Assert.Equal(HotkeyModifiers.Win, binding.Modifiers);
            Assert.Equal('D', binding.VirtualKey);
            Assert.Equal("Win+D", binding.ToDisplayString());
        }

        [Fact]
        public void HotkeyParser_MultipleModifiersAndFunctionKey_ParsesAndFormatsCanonically()
        {
            HotkeyBinding binding = HotkeyParser.Parse("shift + ctrl + alt + f12");

            Assert.Equal(HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift, binding.Modifiers);
            Assert.Equal(0x7B, binding.VirtualKey); // VK_F12
            Assert.Equal("Ctrl+Alt+Shift+F12", binding.ToDisplayString());
        }

        [Fact]
        public void HotkeyParser_Digits_SupportBothBareAndDPrefix()
        {
            HotkeyBinding bare = HotkeyParser.Parse("Alt+5");
            HotkeyBinding prefixed = HotkeyParser.Parse("Alt+D5");

            Assert.Equal(bare, prefixed);
            Assert.Equal('5', bare.VirtualKey);
            Assert.Equal("Alt+5", bare.ToDisplayString());
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("Ctrl+Alt")]
        [InlineData("Ctrl+UnknownKey")]
        [InlineData("Ctrl+A+B")]
        public void HotkeyParser_InvalidInput_ThrowsArgumentException(string input)
        {
            Assert.Throws<ArgumentException>(() => HotkeyParser.Parse(input));
        }

        [Theory]
        [InlineData("Ctrl+OemMinus", "Ctrl+-")]
        [InlineData("Ctrl+Oemplus", "Ctrl+=")]
        [InlineData("Ctrl+OemPeriod", "Ctrl+.")]
        [InlineData("Ctrl+Oemcomma", "Ctrl+,")]
        [InlineData("Ctrl+Oemtilde", "Ctrl+`")]
        [InlineData("Ctrl+OemOpenBrackets", "Ctrl+[")]
        [InlineData("Ctrl+OemCloseBrackets", "Ctrl+]")]
        [InlineData("Ctrl+OemPipe", "Ctrl+\\")]
        [InlineData("Ctrl+OemSemicolon", "Ctrl+;")]
        [InlineData("Ctrl+OemQuotes", "Ctrl+'")]
        [InlineData("Ctrl+OemQuestion", "Ctrl+/")]
        [InlineData("Win+Shift+Space", "Shift+Win+Space")]
        public void HotkeyParser_RoundTripsCanonicalDisplayString(string input, string expectedDisplay)
        {
            HotkeyBinding parsed = HotkeyParser.Parse(input);
            Assert.Equal(expectedDisplay, parsed.ToDisplayString());

            HotkeyBinding reparsed = HotkeyParser.Parse(parsed.ToDisplayString());
            Assert.Equal(parsed, reparsed);
        }

        [Fact]
        public void DiagnosticLog_RespectsCapacityLimit()
        {
            DiagnosticLog log = new DiagnosticLog(capacity: 3);

            for (int i = 0; i < 5; i++)
            {
                log.Record(new DiagnosticEntry(
                    DateTime.UtcNow,
                    i % 2 == 0,
                    AutomationStep.HttpRequest,
                    i % 2 == 0 ? AutomationErrorCode.None : AutomationErrorCode.HttpTimeout,
                    $"msg-{i}",
                    $"detail-{i}",
                    TimeSpan.FromMilliseconds(i * 10)));
            }

            var entries = log.GetEntries();
            Assert.Equal(3, entries.Count);
            Assert.Equal("detail-2", entries[0].TechnicalDetail);
            Assert.Equal("detail-4", entries[2].TechnicalDetail);
            Assert.Equal("detail-3", log.GetLastError()?.TechnicalDetail);
        }

        [Theory]
        [InlineData(new[] { "--config" }, "--config")]
        [InlineData(new[] { "-w", "My App", "-r", @"Order (\d+)" }, "-w \"My App\" -r \"Order (\\d+)\"")]
        [InlineData(new[] { "-r", "say \"hi\"" }, "-r \"say \\\"hi\\\"\"")]
        [InlineData(new[] { "-p", @"C:\Program Files\App\" }, "-p \"C:\\Program Files\\App\\\\\"")]
        public void ElevationHelper_QuoteWindowsArguments_PreservesSpacesQuotesAndTrailingBackslashes(string[] args, string expected)
        {
            Assert.Equal(expected, ElevationHelper.QuoteWindowsArguments(args));
        }
    }
}

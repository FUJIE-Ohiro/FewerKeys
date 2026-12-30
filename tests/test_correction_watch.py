"""Isolated checks for a single explicitly requested correction observation."""
import os
from pathlib import Path
import subprocess
import tempfile
import unittest


TESTS = Path(__file__).resolve().parent
DESKTOP = TESTS.parent / 'src' / 'desktop'


class SingleSentence(unittest.TestCase):
    def test_external_scope(self):
        code = (DESKTOP / 'CorrectionWatch.cs').read_text(encoding='utf8')
        for forbidden in ('DocumentRange', 'GetText(-1)', 'Clipboard', 'Current.Value',
                          'SetWindowsHookEx', 'GetAsyncKeyState', 'AddAutomationFocusChanged',
                          'TreeScope.Subtree', 'TreeScope.Descendants', 'RootElement'):
            self.assertNotIn(forbidden, code)
        self.assertIn('TreeScope.Element', code)
        self.assertIn('Automation.RemoveAutomationEventHandler', code)
        self.assertIn('Automation.RemoveAutomationPropertyChangedEventHandler', code)

    @unittest.skipUnless(os.name == 'nt', 'WPF requires Windows')
    def test_hidden_editors(self):
        fx = Path(os.environ['SystemRoot']) / 'Microsoft.NET/Framework64/v4.0.30319'
        refs = ('System', 'System.Core', 'System.Xaml', 'System.Security',
                'WPF/UIAutomationClient', 'WPF/UIAutomationTypes', 'WPF/WindowsBase',
                'WPF/PresentationCore', 'WPF/PresentationFramework')
        # Simulate focus only on the fixture's never-shown WPF TextBox and
        # shorten deadlines. The production sources stay untouched.
        code = (DESKTOP / 'CorrectionWatch.cs').read_text(encoding='utf8')
        self.assertIn('Lifetime=20000, Quiet=2000', code)
        code = code.replace('Lifetime=20000, Quiet=2000', 'Lifetime=700, Quiet=30')
        with tempfile.TemporaryDirectory() as tmp:
            source = Path(tmp) / 'CorrectionWatch.cs'
            self.assertEqual(code.count('box.IsKeyboardFocused'), 1)
            source.write_text(code.replace('box.IsKeyboardFocused', 'WatchFixture.Focused'), encoding='utf8')
            output = Path(tmp) / 'watch.exe'
            compiler = [
                fx / 'csc.exe', '/noconfig', '/nologo', '/target:exe', '/platform:x64',
                '/langversion:5', '/codepage:65001', '/utf8output', f'/out:{output}',
                *(f'/reference:{fx / name}.dll' for name in refs), source,
            ]

            def verify(expected, *sources):
                subprocess.run([*compiler, *sources], check=True, creationflags=subprocess.CREATE_NO_WINDOW)
                result = subprocess.check_output([output], timeout=30, creationflags=subprocess.CREATE_NO_WINDOW)
                self.assertEqual(result.strip(), str(expected).encode())

            verify(31, DESKTOP / 'Delivery.cs', TESTS / 'correction_watch' / 'Fixture.cs')
            # Substitute only fixture-owned handles, paths and UIA types. No
            # external processes, real input, UIA client or clipboard calls.
            first = code.index('[DllImport')
            last = code.index(';', first) + 1
            self.assertIn('QueryFullProcessImageNameW', code[first:last])
            code = code[:first] + code[last:]
            self.assertNotIn('DllImport', code)
            code = code.replace('box.IsKeyboardFocused', 'Editor.Focused')
            code = code.replace('Thread.Sleep(180)', 'Thread.Sleep(15)')
            code = code.replace('Thread.Sleep(150)', 'Thread.Sleep(10)')
            source.write_text(code.replace('Milliseconds+750', 'Milliseconds+30'), encoding='utf8')
            verify(34, TESTS / 'correction_watch' / 'Editor.cs')


if __name__ == '__main__':
    unittest.main()

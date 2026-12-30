using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    // Exercise the actual model dialog without opening a browser, file manager or network connection.
    private void CheckModelActions()
    {
        var inventory = engine.Inventory ?? throw new InvalidOperationException("Inventory missing");
        var actions = host.Children[^1].GetVisualDescendants().OfType<Button>().ToArray();
        Button ActionButton(string id) => actions.Single(b => AutomationProperties.GetAutomationId(b) == id);
        Checks.Require(ActionButton("models-folder").IsEnabled, "Missing model store shortcut");
        int previous = model;
        long previousRevision = revision;
        try
        {
            foreach (var item in inventory)
            {
                var source = ActionButton($"source-{item.Id}");
                var folder = ActionButton($"folder-{item.Id}");
                Checks.Require(source.IsEnabled && ModelSource(item.Source) != null, $"Model URL · {item.Id}");
                Checks.Require(folder.IsEnabled == item.Installed && (!item.Installed ||
                    AutomationProperties.GetHelpText(folder)?.Contains(item.Path, StringComparison.OrdinalIgnoreCase) == true),
                    $"Model directory · {item.Id}");
                var button = ActionButton($"model-{item.Id}");
                int index = RecognizerIndex(item.Id);
                if (!item.Installed || index < 0)
                {
                    Checks.Require(button.IsEnabled == !item.Installed, $"Model state · {item.Id}");
                    continue;
                }
                if (model != index)
                {
                    Checks.Require(button.IsEnabled, $"Unavailable recognizer · {item.Id}");
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
                }
                Checks.Require(model == index && modelBox.SelectedIndex == index && !button.IsEnabled &&
                    AutomationProperties.GetName(button) == T("Selected", "Выбрана") &&
                    languageBox.IsEnabled == (index < 3), $"Use recognizer · {item.Id}");
            }
        }
        finally
        {
            modelBox.SelectedIndex = previous;
            revision = previousRevision;
            UpdateTitle();
            State();
        }

        foreach (var url in new[] { "file:///C:/program.exe", "http://github.com/", "https://github.com@localhost/",
                     "https://github.com.example.org/", "https://github.com:444/" })
            Checks.Require(ModelSource(url) == null, $"Unexpected source · {url}");
        const string root = @"C:\Models";
        var sample = inventory.First() with { Installed = true, Path = @"C:\Models\проверка 1" };
        Checks.Require(ModelFolder(root, sample) == sample.Path, "Unicode model path rejected");
        foreach (var path in new[] { @"C:\Models2\Other", @"C:\Models\..\Other", @"\\server\share", "test" })
            Checks.Require(ModelFolder(root, sample with { Path = path }) == null, $"Unexpected model path · {path}");
    }
}

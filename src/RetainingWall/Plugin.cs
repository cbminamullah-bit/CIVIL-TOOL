using System;
using System.Windows.Input;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Windows;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace CivilRetainingWall
{
    public sealed class Plugin : IExtensionApplication
    {
        private const string TabId = "CIVIL_RETAINING_WALL_TAB";
        public void Initialize() { AcApp.Idle += OnIdle; }
        public void Terminate() { AcApp.Idle -= OnIdle; }
        private static void OnIdle(object sender, EventArgs e)
        {
            try { if (AddRibbon()) AcApp.Idle -= OnIdle; }
            catch (System.Exception) { AcApp.Idle -= OnIdle; } // Commands remain available if ribbon is unavailable.
        }
        internal static bool AddRibbon()
        {
            var ribbon = ComponentManager.Ribbon;
            if (ribbon == null) return false;
            foreach (RibbonTab existing in ribbon.Tabs) if (existing.Id == TabId) return true;
            var tab = new RibbonTab { Title = "Retaining Wall", Id = TabId };
            var source = new RibbonPanelSource { Title = "Parametric Wall" };
            source.Items.Add(Button("Create", "RWALLCREATE"));
            source.Items.Add(Button("Edit / Regenerate", "RWALLEDIT"));
            source.Items.Add(Button("Inspect", "RWALLINFO"));
            tab.Panels.Add(new RibbonPanel { Source = source });
            ribbon.Tabs.Add(tab);
            return true;
        }
        private static RibbonButton Button(string title, string command)
        {
            return new RibbonButton { Text = title, ShowText = true, CommandParameter = command, CommandHandler = new RibbonCommand() };
        }
        private sealed class RibbonCommand : ICommand
        {
            public event EventHandler CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object parameter) { return AcApp.DocumentManager.MdiActiveDocument != null; }
            public void Execute(object parameter)
            {
                var button = parameter as RibbonButton;
                var doc = AcApp.DocumentManager.MdiActiveDocument;
                if (doc != null && button != null && button.CommandParameter is string)
                    doc.SendStringToExecute("_." + (string)button.CommandParameter + " ", true, false, false);
            }
        }
    }
}

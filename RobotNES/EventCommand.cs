using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Input;

namespace RobotNES;

/// <summary>
/// A Freezable that inherits DataContext, so a Binding can be applied to its ValueProperty.
/// WPF refuses to apply Binding expressions directly to attached properties, so this hosts the
/// bindable command parameter for <see cref="EventCommand"/>.
/// </summary>
public sealed class BindingHelper : Freezable
{
    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(object), typeof(BindingHelper),
            new PropertyMetadata(null));

    public object? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    protected override Freezable CreateInstanceCore() => new BindingHelper();
}

/// <summary>
/// MarkupExtension so a Binding can be carried onto an attached property:
///   local:EventCommand.CommandParameter="{local:BindingHelperBinding {Binding SelectedItem}}"
/// The ctor receives the raw Binding (via ConstructorArgument, so the parser does not try to
/// bind the extension itself) and installs it on the Freezable's DataContext-inheriting DP.
/// </summary>
[MarkupExtensionReturnType(typeof(BindingHelper))]
public sealed class BindingHelperBindingExtension : MarkupExtension
{
    public BindingHelperBindingExtension()
    {
    }

    public BindingHelperBindingExtension(BindingBase binding)
    {
        Binding = binding;
    }

    public BindingBase? Binding { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var helper = new BindingHelper();
        if (Binding is not null)
            BindingOperations.SetBinding(helper, BindingHelper.ValueProperty, Binding);
        return helper;
    }
}

/// <summary>
/// Reusable MVVM bridge for routed events WPF cannot express as an InputBinding (there is no
/// double-click gesture, and GridView cells swallow the mouse). Bind the event straight to a
/// command in XAML with zero code-behind:
///
///   local:EventCommand.Command="{Binding OpenFileCommand}"
///   local:EventCommand.CommandParameter="{local:BindingHelperBinding {Binding SelectedItem}}"
///
/// The command executes with the parameter resolved from the ViewModel's DataContext.
/// </summary>
public static class EventCommand
{
    public static readonly DependencyProperty CommandProperty =
        DependencyProperty.RegisterAttached("Command", typeof(ICommand), typeof(EventCommand),
            new PropertyMetadata(OnCommandChanged));

    public static ICommand GetCommand(DependencyObject obj) => (ICommand)obj.GetValue(CommandProperty);
    public static void SetCommand(DependencyObject obj, ICommand value) => obj.SetValue(CommandProperty, value);

    public static readonly DependencyProperty CommandParameterProperty =
        DependencyProperty.RegisterAttached("CommandParameter", typeof(BindingHelper), typeof(EventCommand),
            new PropertyMetadata(null));

    public static BindingHelper? GetCommandParameter(DependencyObject obj) => (BindingHelper?)obj.GetValue(CommandParameterProperty);
    public static void SetCommandParameter(DependencyObject obj, BindingHelper? value) => obj.SetValue(CommandParameterProperty, value);

    public static readonly DependencyProperty RequiresRowHitProperty =
        DependencyProperty.RegisterAttached("RequiresRowHit", typeof(bool), typeof(EventCommand),
            new PropertyMetadata(false));

    public static bool GetRequiresRowHit(DependencyObject obj) => (bool)obj.GetValue(RequiresRowHitProperty);
    public static void SetRequiresRowHit(DependencyObject obj, bool value) => obj.SetValue(RequiresRowHitProperty, value);

    private static readonly DependencyProperty BridgeProperty =
        DependencyProperty.RegisterAttached("Bridge", typeof(Bridge), typeof(EventCommand),
            new PropertyMetadata(null));

    private static void OnCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Control element)
            return;

        var bridge = (Bridge?)element.GetValue(BridgeProperty);
        if (GetCommand(element) is not null)
        {
            if (bridge is null)
            {
                bridge = new Bridge(element);
                element.SetValue(BridgeProperty, bridge);
                element.MouseDoubleClick += bridge.OnDoubleClick;
                bridge.RequiresRowHit = GetRequiresRowHit(element);
            }
        }
        else if (bridge is not null)
        {
            element.MouseDoubleClick -= bridge.OnDoubleClick;
            element.ClearValue(BridgeProperty);
        }
    }

    private sealed class Bridge
    {
        private readonly Control _element;

        public bool RequiresRowHit { get; set; }

        public Bridge(Control element) => _element = element;

        public void OnDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (RequiresRowHit && !IsDataRowHit(e.OriginalSource as DependencyObject))
                return;

            var command = GetCommand(_element);
            if (command?.CanExecute(null) != true)
                return;

            command.Execute(GetCommandParameter(_element)?.Value);
            e.Handled = true;
        }

        private bool IsDataRowHit(DependencyObject? src)
        {
            while (src is not null && !ReferenceEquals(src, _element))
            {
                if (src is ListViewItem)
                    return true;
                if (src is GridViewHeaderRowPresenter)
                    return false;
                src = src is Visual or Visual3D ? VisualTreeHelper.GetParent(src) : LogicalTreeHelper.GetParent(src);
            }
            return false;
        }
    }
}

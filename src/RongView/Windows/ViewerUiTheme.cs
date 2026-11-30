using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace RongView
{
    internal sealed class ViewerUiTheme
    {
        private readonly bool light;
        internal ViewerUiTheme(bool light) { this.light = light; }
        internal Brush ThemeBrush(string role) { var brush = (Brush)new BrushConverter().ConvertFromString(Hex(light, role)); brush.Freeze(); return brush; }
        internal static void Apply(Window window, bool light)
        {
            var theme = new ViewerUiTheme(light);
            window.Background = theme.ThemeBrush("Window"); window.Foreground = theme.ThemeBrush("Text");
            window.FontFamily = new FontFamily("Segoe UI"); window.FontSize = 13;
            window.Resources[typeof(Button)] = theme.ButtonStyle(); window.Resources[typeof(TextBox)] = theme.TextBoxStyle();
        }
        internal static string Hex(bool light, string role)
        {
            switch (role)
            {
                case "Window": return light ? "#F7F8F8" : "#111318";
                case "Surface": return light ? "#FFFFFF" : "#171A20";
                case "SurfaceAlt": return light ? "#F2F4F4" : "#14171C";
                case "Panel": return light ? "#F7F8F8" : "#15181D";
                case "PanelAlt": return light ? "#FFFFFF" : "#12151A";
                case "Border": return light ? "#D8DCDE" : "#2A3038";
                case "Text": return light ? "#202326" : "#E7EAEF";
                case "SectionText": return light ? "#292D31" : "#DCE1E8";
                case "MutedText": return light ? "#697078" : "#98A1AC";
                case "Icon": return light ? "#515860" : "#ADB4BE";
                case "IconHover": return light ? "#202326" : "#F1F3F6";
                case "IconPressed": return light ? "#101214" : "#FFFFFF";
                case "Hover": return light ? "#EEF1F1" : "#20252C";
                case "Pressed": return light ? "#E4E8E7" : "#272D36";
                case "Separator": return light ? "#DDE0E1" : "#292E36";
                case "MenuSurface": return light ? "#FFFFFF" : "#181B21";
                case "MenuBorder": return light ? "#D4D8DA" : "#343A43";
                case "MenuHover": return light ? "#EDF3F1" : "#242B32";
                case "MenuShortcut": return light ? "#747B83" : "#98A2AD";
                case "Danger": return light ? "#C93645" : "#FF6B78";
                case "Input": return light ? "#FFFFFF" : "#1A1E24";
                case "Button": return light ? "#FFFFFF" : "#20252C";
                case "ButtonBorder": return light ? "#CDD2D4" : "#343B45";
                case "ButtonHoverBorder": return light ? "#679D8D" : "#578F81";
                case "Selection": return light ? "#E6F1EE" : "#26332F";
                case "SelectionHover": return light ? "#EFF5F3" : "#1D2724";
                case "Accent": return light ? "#2FA17F" : "#4FC5A3";
                case "AccentHover": return light ? "#258B6D" : "#68D2B5";
                case "AccentPressed": return light ? "#23785F" : "#36A786";
                case "AccentText": return light ? "#FFFFFF" : "#071A14";
                case "Focus": return light ? "#2FA17F" : "#6AD8BA";
                case "CheckBoxSurface": return light ? "#FFFFFF" : "#15191F";
                case "CheckBoxBorder": return light ? "#929AA2" : "#606A76";
                case "CheckBoxHoverSurface": return light ? "#F1F7F5" : "#1C2927";
                case "CheckBoxHoverBorder": return light ? "#3F9178" : "#7EDCC2";
                case "CheckMark": return light ? "#FFFFFF" : "#071A14";
                case "ScrollThumb": return light ? "#AEB4B8" : "#59636E";
                case "ScrollThumbHover": return light ? "#858D94" : "#7A8693";
                case "CheckerBase": return light ? "#F7F8F8" : "#181C21";
                case "CheckerCell": return light ? "#E9ECEC" : "#22272E";
                case "NavigationSurface": return light ? "#F2F7F8F9" : "#E01B1F25";
                case "NavigationSurfaceHover": return light ? "#FCFFFFFF" : "#F4262C34";
                case "NavigationBorder": return light ? "#B5B8C0C7" : "#806A7480";
                case "NavigationBorderHover": return light ? "#D08E99A4" : "#B096A1AE";
                case "NavigationGlyph": return light ? "#5D6670" : "#D7DDE5";
                case "NavigationGlyphHover": return light ? "#22282E" : "#FFFFFF";
                default: return light ? "#202326" : "#E7EAEF";
            }
        }
        internal Style TextBoxStyle()
        {
            var style = new Style(typeof(TextBox));
            style.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("Text")));
            style.Setters.Add(new Setter(Control.BackgroundProperty, ThemeBrush("Input")));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, ThemeBrush("ButtonBorder")));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(7, 2, 7, 2)));
            style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            style.Setters.Add(new Setter(Control.SnapsToDevicePixelsProperty, true));

            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            border.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderThicknessProperty, new Binding("BorderThickness") { RelativeSource = RelativeSource.TemplatedParent });

            var contentHost = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
            contentHost.SetValue(ScrollViewer.MarginProperty, new Thickness(0));
            border.AppendChild(contentHost);

            var template = new ControlTemplate(typeof(TextBox)) { VisualTree = border };
            style.Setters.Add(new Setter(Control.TemplateProperty, template));

            var focus = new Trigger { Property = UIElement.IsKeyboardFocusWithinProperty, Value = true };
            focus.Setters.Add(new Setter(Control.BorderBrushProperty, ThemeBrush("Focus")));
            style.Triggers.Add(focus);

            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(Control.OpacityProperty, 0.55));
            style.Triggers.Add(disabled);
            return style;
        }
        internal Style ButtonStyle()
        {
            return CreateButtonStyle(false, false, 7);
        }

        internal Style ToolbarButtonStyle(bool danger = false, double radius = 7)
        {
            return CreateButtonStyle(true, danger, radius);
        }

        private Style CreateButtonStyle(bool toolbar, bool danger, double radius)
        {
            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush(danger ? "Danger" : toolbar ? "Icon" : "Text")));
            style.Setters.Add(new Setter(Control.BackgroundProperty, toolbar ? Brushes.Transparent : ThemeBrush("Button")));
            style.Setters.Add(new Setter(Control.BorderBrushProperty, toolbar ? Brushes.Transparent : ThemeBrush("ButtonBorder")));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            if (!toolbar)
            {
                style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 4, 12, 4)));
                style.Setters.Add(new Setter(Control.MinHeightProperty, 32.0));
            }
            style.Setters.Add(new Setter(Control.SnapsToDevicePixelsProperty, true));
            style.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));

            // Keep the rounded outline inside the layout slot at fractional monitor scales.
            // Changing state never changes the content bounds or the hit area.
            var grid = new FrameworkElementFactory(typeof(Grid));
            grid.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
            var border = new FrameworkElementFactory(typeof(Border), "ButtonFrame");
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            border.SetValue(FrameworkElement.MarginProperty, new Thickness(1));
            border.SetValue(FrameworkElement.UseLayoutRoundingProperty, false);
            border.SetValue(UIElement.SnapsToDevicePixelsProperty, false);
            border.SetValue(UIElement.IsHitTestVisibleProperty, false);
            border.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderBrushProperty, new Binding("BorderBrush") { RelativeSource = RelativeSource.TemplatedParent });
            border.SetBinding(Border.BorderThicknessProperty, new Binding("BorderThickness") { RelativeSource = RelativeSource.TemplatedParent });
            grid.AppendChild(border);

            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            content.SetBinding(ContentPresenter.MarginProperty, new Binding("Padding") { RelativeSource = RelativeSource.TemplatedParent });
            grid.AppendChild(content);

            var template = new ControlTemplate(typeof(Button)) { VisualTree = grid };
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            if (!toolbar)
            {
                var primary = new Trigger { Property = FrameworkElement.TagProperty, Value = "PrimarySettingsButton" };
                primary.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush("AccentText")));
                AddButtonFrameColors(primary.Setters, "Accent", "Accent");
                template.Triggers.Add(primary);
            }

            AddButtonState(template, UIElement.IsMouseOverProperty, "Hover", "ButtonHoverBorder", toolbar && !danger ? "IconHover" : null);
            if (toolbar)
                AddButtonState(template, Selector.IsSelectedProperty, "Selection", "ButtonHoverBorder", danger ? null : "IconHover");
            AddButtonState(template, ButtonBase.IsPressedProperty, "Pressed", "Focus", toolbar && !danger ? "IconPressed" : null);
            if (!toolbar)
            {
                AddPrimaryButtonState(template, UIElement.IsMouseOverProperty, "AccentHover");
                AddPrimaryButtonState(template, ButtonBase.IsPressedProperty, "AccentPressed");
            }

            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(Control.OpacityProperty, toolbar ? 0.45 : 0.55));
            style.Triggers.Add(disabled);
            var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, ThemeBrush("Focus"), "ButtonFrame"));
            template.Triggers.Add(focus);
            if (!toolbar)
            {
                var primaryFocus = new MultiTrigger();
                primaryFocus.Conditions.Add(new Condition(FrameworkElement.TagProperty, "PrimarySettingsButton"));
                primaryFocus.Conditions.Add(new Condition(UIElement.IsKeyboardFocusedProperty, true));
                primaryFocus.Setters.Add(new Setter(Border.BorderBrushProperty, ThemeBrush("AccentText"), "ButtonFrame"));
                template.Triggers.Add(primaryFocus);
            }
            return style;
        }

        private void AddButtonState(ControlTemplate template, DependencyProperty property, string background, string outline, string foreground)
        {
            var trigger = new MultiTrigger();
            trigger.Conditions.Add(new Condition(UIElement.IsEnabledProperty, true));
            trigger.Conditions.Add(new Condition(property, true));
            AddButtonFrameColors(trigger.Setters, background, outline);
            if (foreground != null) trigger.Setters.Add(new Setter(Control.ForegroundProperty, ThemeBrush(foreground)));
            template.Triggers.Add(trigger);
        }

        private void AddPrimaryButtonState(ControlTemplate template, DependencyProperty property, string accent)
        {
            var trigger = new MultiTrigger();
            trigger.Conditions.Add(new Condition(FrameworkElement.TagProperty, "PrimarySettingsButton"));
            trigger.Conditions.Add(new Condition(UIElement.IsEnabledProperty, true));
            trigger.Conditions.Add(new Condition(property, true));
            AddButtonFrameColors(trigger.Setters, accent, accent);
            template.Triggers.Add(trigger);
        }

        private void AddButtonFrameColors(SetterBaseCollection setters, string background, string outline)
        {
            setters.Add(new Setter(Border.BackgroundProperty, ThemeBrush(background), "ButtonFrame"));
            setters.Add(new Setter(Border.BorderBrushProperty, ThemeBrush(outline), "ButtonFrame"));
        }
    }
}

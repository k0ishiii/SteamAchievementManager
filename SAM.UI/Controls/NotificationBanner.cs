/* Copyright (c) 2024 Rick (rick 'at' gibbed 'dot' us)
 *
 * This software is provided 'as-is', without any express or implied
 * warranty. In no event will the authors be held liable for any damages
 * arising from the use of this software.
 *
 * Permission is granted to anyone to use this software for any purpose,
 * including commercial applications, and to alter it and redistribute it
 * freely, subject to the following restrictions:
 *
 * 1. The origin of this software must not be misrepresented; you must not
 *    claim that you wrote the original software. If you use this software
 *    in a product, an acknowledgment in the product documentation would
 *    be appreciated but is not required.
 *
 * 2. Altered source versions must be plainly marked as such, and must not
 *    be misrepresented as being the original software.
 *
 * 3. This notice may not be removed or altered from any source
 *    distribution.
 */

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SAM.UI.Controls
{
    public enum NotificationSeverity
    {
        Error,
        Warning,
        Success,
    }

    /// <summary>
    /// A dismissible, non-modal strip for something that just happened: a failure worth an
    /// optional retry, or a brief confirmation.
    /// </summary>
    /// <remarks>
    /// Deliberately not a <see cref="System.Windows.MessageBox"/>: a transient result should
    /// not stop the user from doing anything else while they decide whether to act on it, and
    /// several can arrive faster than a person can dismiss modal dialogs one at a time. Compare
    /// the shells' own "Steam disconnected" banner, which is for a standing condition that
    /// outlives any one acknowledgement rather than a one-off result.
    /// </remarks>
    public class NotificationBanner : Control
    {
        static NotificationBanner()
        {
            DefaultStyleKeyProperty.OverrideMetadata(
                typeof(NotificationBanner),
                new FrameworkPropertyMetadata(typeof(NotificationBanner)));
        }

        public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(
            nameof(IsOpen),
            typeof(bool),
            typeof(NotificationBanner),
            new FrameworkPropertyMetadata(false, OnIsOpenChanged));

        public static readonly DependencyProperty SuccessCloseDelayProperty = DependencyProperty.Register(
            nameof(SuccessCloseDelay),
            typeof(TimeSpan),
            typeof(NotificationBanner),
            new FrameworkPropertyMetadata(TimeSpan.FromSeconds(6)));

        public static readonly DependencyProperty MessageProperty = DependencyProperty.Register(
            nameof(Message),
            typeof(string),
            typeof(NotificationBanner),
            new PropertyMetadata(""));

        public static readonly DependencyProperty SeverityProperty = DependencyProperty.Register(
            nameof(Severity),
            typeof(NotificationSeverity),
            typeof(NotificationBanner),
            new FrameworkPropertyMetadata(NotificationSeverity.Error));

        public static readonly DependencyProperty RetryCommandProperty = DependencyProperty.Register(
            nameof(RetryCommand),
            typeof(ICommand),
            typeof(NotificationBanner),
            new FrameworkPropertyMetadata(null));

        public static readonly DependencyProperty ActionTextProperty = DependencyProperty.Register(
            nameof(ActionText),
            typeof(string),
            typeof(NotificationBanner),
            new FrameworkPropertyMetadata(DefaultActionText));

        public static readonly DependencyProperty ActionIconProperty = DependencyProperty.Register(
            nameof(ActionIcon),
            typeof(Geometry),
            typeof(NotificationBanner),
            new FrameworkPropertyMetadata(null));

        /// <summary>The label of the action button when no other is given.</summary>
        public const string DefaultActionText = "Retry";

        private Button _RetryButton;
        private Button _DismissButton;
        private DispatcherTimer _CloseTimer;

        /// <summary>Whether the banner is currently shown. Set by the host to raise one.</summary>
        public bool IsOpen
        {
            get => (bool)this.GetValue(IsOpenProperty);
            set => this.SetValue(IsOpenProperty, value);
        }

        public string Message
        {
            get => (string)this.GetValue(MessageProperty);
            set => this.SetValue(MessageProperty, value);
        }

        public NotificationSeverity Severity
        {
            get => (NotificationSeverity)this.GetValue(SeverityProperty);
            set => this.SetValue(SeverityProperty, value);
        }

        /// <summary>
        /// What Retry does, or <see langword="null"/> to hide the Retry button entirely --
        /// there is nothing to offer retrying a validation message, for instance.
        /// </summary>
        public ICommand RetryCommand
        {
            get => (ICommand)this.GetValue(RetryCommandProperty);
            set => this.SetValue(RetryCommandProperty, value);
        }

        /// <summary>
        /// The label of the button that runs <see cref="RetryCommand"/>: "Retry" unless a notification
        /// offers something else, such as "Undo".
        /// </summary>
        public string ActionText
        {
            get => (string)this.GetValue(ActionTextProperty);
            set => this.SetValue(ActionTextProperty, value);
        }

        /// <summary>The icon beside <see cref="ActionText"/>; <see langword="null"/> shows the retry arrow.</summary>
        public Geometry ActionIcon
        {
            get => (Geometry)this.GetValue(ActionIconProperty);
            set => this.SetValue(ActionIconProperty, value);
        }

        /// <summary>
        /// How long a success stays up before closing on its own; <see cref="TimeSpan.Zero"/>
        /// keeps it until dismissed. Errors and warnings always wait for the user.
        /// </summary>
        /// <remarks>
        /// A confirmation is only true of the moment it was raised. Left up, "Stored 3
        /// achievements" went on sitting above the list while the next batch of changes was
        /// being staged -- exactly when it is most likely to be read as covering those too. An
        /// error or a warning asks for something, so it stays. The countdown is held while the
        /// pointer or the keyboard is on the banner, so it never closes under someone reading it
        /// or reaching for its buttons.
        /// </remarks>
        public TimeSpan SuccessCloseDelay
        {
            get => (TimeSpan)this.GetValue(SuccessCloseDelayProperty);
            set => this.SetValue(SuccessCloseDelayProperty, value);
        }

        /// <summary>
        /// Raises the banner with a new message in place of whatever it was showing, restarting
        /// a success's countdown -- also when the text repeats the last one, which setting the
        /// properties one by one would not register as a change.
        /// </summary>
        public void Show(string message, NotificationSeverity severity, ICommand retryCommand)
        {
            this.Show(message, severity, retryCommand, DefaultActionText, null);
        }

        /// <summary>
        /// As <see cref="Show(string, NotificationSeverity, ICommand)"/>, with the action button labelled
        /// <paramref name="actionText"/> and drawn with <paramref name="actionIcon"/>.
        /// </summary>
        public void Show(string message, NotificationSeverity severity, ICommand command, string actionText, Geometry actionIcon)
        {
            this.Message = message;
            this.Severity = severity;
            this.RetryCommand = command;
            this.ActionText = string.IsNullOrEmpty(actionText) == true ? DefaultActionText : actionText;
            this.ActionIcon = actionIcon;
            this.IsOpen = true;
            this.ScheduleClose();
        }

        private static void OnIsOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            ((NotificationBanner)d).ScheduleClose();
        }

        private void ScheduleClose()
        {
            this._CloseTimer?.Stop();

            if (this.IsOpen == false ||
                this.Severity != NotificationSeverity.Success ||
                this.SuccessCloseDelay <= TimeSpan.Zero ||
                this.IsMouseOver == true ||
                this.IsKeyboardFocusWithin == true)
            {
                return;
            }

            if (this._CloseTimer == null)
            {
                this._CloseTimer = new(DispatcherPriority.Normal, this.Dispatcher);
                this._CloseTimer.Tick += this.OnCloseTimerTick;
            }

            this._CloseTimer.Interval = this.SuccessCloseDelay;
            this._CloseTimer.Start();
        }

        private void OnCloseTimerTick(object sender, EventArgs e)
        {
            this._CloseTimer.Stop();
            this.IsOpen = false;
        }

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            base.OnMouseEnter(e);
            this._CloseTimer?.Stop();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            this.ScheduleClose();
        }

        /// <summary>Held open, too, while the keyboard is on one of its buttons.</summary>
        protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnIsKeyboardFocusWithinChanged(e);
            if ((bool)e.NewValue == true)
            {
                this._CloseTimer?.Stop();
            }
            else
            {
                this.ScheduleClose();
            }
        }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            if (this._DismissButton != null)
            {
                this._DismissButton.Click -= this.OnDismissClicked;
            }
            if (this._RetryButton != null)
            {
                this._RetryButton.Click -= this.OnRetryClicked;
            }

            this._DismissButton = this.GetTemplateChild("PART_DismissButton") as Button;
            this._RetryButton = this.GetTemplateChild("PART_RetryButton") as Button;

            if (this._DismissButton != null)
            {
                this._DismissButton.Click += this.OnDismissClicked;
            }
            if (this._RetryButton != null)
            {
                this._RetryButton.Click += this.OnRetryClicked;
            }
        }

        private void OnDismissClicked(object sender, RoutedEventArgs e)
        {
            this.IsOpen = false;
        }

        private void OnRetryClicked(object sender, RoutedEventArgs e)
        {
            // Closed first: the retry itself, if it fails too, raises a fresh notification
            // rather than leaving this one's Retry button sitting there while a new attempt
            // is already running.
            this.IsOpen = false;

            var command = this.RetryCommand;
            if (command != null && command.CanExecute(null) == true)
            {
                command.Execute(null);
            }
        }
    }
}

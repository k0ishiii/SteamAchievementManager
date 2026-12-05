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
using System.Collections.Generic;
using System.Globalization;
using SAM.Core.Steam.Schema;

namespace SAM.Core.ViewModels
{
    /// <summary>
    /// One editable game statistic. The value is edited as text so a half-typed entry does
    /// not have to be a valid number, with validation reported alongside it.
    /// </summary>
    public abstract class StatViewModel : ObservableObject
    {
        private string _ValueText;
        private string _ValidationError;
        private bool _IsModified;

        protected StatViewModel(StatDefinition definition)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            this.Id = definition.Id;
            this.ApplyDefinition(definition);
        }

        public string Id { get; }

        public string DisplayName { get; private set; }

        public int Permission { get; private set; }

        /// <summary>
        /// True when the schema marks this stat as one only the game's own servers may set.
        /// </summary>
        public bool IsSetByTrustedGameServer { get; private set; }

        /// <summary>Steam refuses writes to these; the editor shows them read-only.</summary>
        /// <remarks>
        /// Only bit 1 (0b10) of a stat's Permission marks it as restricted. Unlike an
        /// achievement's Permission (masked with 3, see
        /// <see cref="AchievementViewModel.IsProtected"/>), a stat's bit 0 is unrelated schema
        /// bookkeeping and does not indicate Steam restricts writes to it, so including it here
        /// would flag stats as protected that are not.
        ///
        /// A stat the schema marks as set by a trusted game server is folded in here rather than
        /// given a mechanism of its own: Steam states plainly that stats settable by game servers
        /// cannot be set by clients, so offering an edit for one only produces a write Steam is
        /// certain to refuse. Read-only is already what this application does with a stat it
        /// cannot write, and this is the same condition arriving by a different route.
        /// </remarks>
        public bool IsProtected => (this.Permission & 2) != 0 || this.IsSetByTrustedGameServer == true;

        /// <summary>Why a protected stat cannot be edited, in the terms the user can act on.</summary>
        protected string ProtectedReason => this.IsSetByTrustedGameServer == true
            ? "Only the game's own servers can set this stat."
            : "This stat is protected and cannot be modified.";

        public abstract bool IsIncrementOnly { get; }

        public abstract string TypeName { get; }

        /// <summary>
        /// The value Steam last confirmed, formatted for display. Shown beside the editor while
        /// an edit is staged, so what is being changed from stays visible.
        /// </summary>
        public abstract string StoredValueText { get; }

        /// <summary>
        /// The rules this statistic is checked against, in one line, for the editor's tooltip.
        /// <see langword="null"/> when the game declared none, so no tooltip is shown at all.
        /// </summary>
        public abstract string ConstraintSummary { get; }

        /// <summary>
        /// Assembles the constraint line shared by both editors. Only rules the game actually
        /// declared appear: a stat with no limits should read as having none rather than being
        /// described in terms of the underlying numeric type's own bounds.
        /// </summary>
        protected string BuildConstraintSummary(string minimum, string maximum, string maximumChange)
        {
            List<string> parts = new();

            if (this.IsSetByTrustedGameServer == true)
            {
                parts.Add("Only the game's own servers can set this statistic");
            }
            else if (this.IsProtected == true)
            {
                parts.Add("Protected by the game; it cannot be changed here");
            }

            if (minimum != null && maximum != null)
            {
                parts.Add($"Between {minimum} and {maximum}");
            }
            else if (minimum != null)
            {
                parts.Add($"At least {minimum}");
            }
            else if (maximum != null)
            {
                parts.Add($"At most {maximum}");
            }

            if (this.IsIncrementOnly == true)
            {
                parts.Add("Can only increase");
            }

            if (maximumChange != null)
            {
                parts.Add($"Can change by at most {maximumChange} at a time");
            }

            // A statistic with no declared rules gets null rather than an empty string, so
            // the editor has no tooltip at all instead of popping an empty one.
            return parts.Count == 0
                ? null
                : string.Join(" \u00b7 ", parts);
        }

        /// <summary>A short note on why a stat cannot be edited freely, or an empty string.</summary>
        public string Extra
        {
            get
            {
                if (this.IsSetByTrustedGameServer == true)
                {
                    return "set by game server";
                }
                if (this.IsProtected == true)
                {
                    return "protected";
                }
                return this.IsIncrementOnly == true ? "increment only" : "";
            }
        }

        public string ValueText
        {
            get => this._ValueText;
            set
            {
                if (this.Set(ref this._ValueText, value) == false)
                {
                    return;
                }

                this.Validate();
            }
        }

        public string ValidationError
        {
            get => this._ValidationError;
            private set
            {
                if (this.Set(ref this._ValidationError, value) == true)
                {
                    this.Raise(nameof(this.HasError));
                }
            }
        }

        public bool HasError => string.IsNullOrEmpty(this._ValidationError) == false;

        public bool IsModified
        {
            get => this._IsModified;
            protected set => this.Set(ref this._IsModified, value);
        }

        internal event Action<StatViewModel> Changed;

        public bool Matches(string search)
        {
            if (string.IsNullOrEmpty(search) == true)
            {
                return true;
            }

            return (this.DisplayName != null && this.DisplayName.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0) ||
                   (this.Id != null && this.Id.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>
        /// Writes the pending value through a service, and remembers it as the value a later
        /// confirmation of this store confirms. Returns false on refusal.
        /// </summary>
        internal abstract bool Store(Steam.ISteamStatsService steam);

        /// <summary>
        /// Writes the last stored value back through a service, undoing a <see cref="Store"/>
        /// whose batch then failed before it could be committed. Returns false on refusal.
        /// </summary>
        internal abstract bool RestoreStored(Steam.ISteamStatsService steam);

        /// <summary>
        /// Accepts the value the last <see cref="Store"/> sent as the stored truth, once Steam
        /// has confirmed it, and re-checks whatever the editor holds now against it.
        /// </summary>
        /// <remarks>
        /// The value that was sent, not the pending one: the editor stays usable while a store
        /// waits for Steam's verdict, so a value typed in that window -- Ctrl+S mid-entry is
        /// enough -- was never part of what Steam is confirming. Accepting the pending value
        /// reported it as stored, and left nothing pending for the next store to send. The
        /// re-check matters for the same reason: increment-only and the per-update limit are
        /// measured from the stored value, which has just moved.
        /// </remarks>
        internal abstract void AcceptStored();

        /// <summary>
        /// Stages a value that arrived as a number rather than as typed text -- an imported
        /// snapshot's -- by formatting it exactly the way this editor reads what is typed.
        /// </summary>
        /// <remarks>
        /// The editor parses <see cref="ValueText"/> with the current culture, so the text has to
        /// be written in that culture too. The import used to format invariantly, which on any
        /// system whose decimal separator is not a period -- Italian, German, French and many
        /// more -- turned every fractional value in the snapshot into a validation error.
        /// </remarks>
        internal abstract void StageImportedValue(double value);

        /// <summary>
        /// Whether staging <paramref name="value"/> through <see cref="StageImportedValue"/> would
        /// change what this editor holds -- judged the way staging would round or narrow it.
        /// </summary>
        internal abstract bool WouldChange(double value);

        protected void SetInitialText(string text)
        {
            this._ValueText = text;
            this._ValidationError = null;
            this._IsModified = false;
            this.Raise(nameof(this.ValueText), nameof(this.ValidationError), nameof(this.HasError), nameof(this.IsModified));
        }

        /// <summary>
        /// Sets the fields derived from the schema definition. Shared by the constructor and by
        /// a reload's in-place refresh of a reused instance, so a redelivered schema with
        /// different display text or a different permission is not left stale on an instance
        /// that was reused rather than reconstructed.
        /// </summary>
        protected void ApplyDefinition(StatDefinition definition)
        {
            this.DisplayName = string.IsNullOrEmpty(definition.DisplayName) == true
                ? definition.Id
                : definition.DisplayName;
            this.Permission = definition.Permission;
            this.IsSetByTrustedGameServer = definition.SetByTrustedGameServer;
        }

        protected abstract void Validate();

        protected void ReportValidation(string error, bool isModified)
        {
            this.ValidationError = error;
            this.IsModified = isModified;
            this.Changed?.Invoke(this);
        }

        public override string ToString() => $"{this.DisplayName} = {this._ValueText}";
    }

    public sealed class IntegerStatViewModel : StatViewModel
    {
        private IntegerStatDefinition _Definition;

        private int _OriginalValue;
        private int _PendingValue;
        private int _SentValue;

        public IntegerStatViewModel(IntegerStatDefinition definition, int value)
            : base(definition)
        {
            this._Definition = definition;
            this._OriginalValue = value;
            this._PendingValue = value;
            this._SentValue = value;
            this.SetInitialText(value.ToString(CultureInfo.CurrentCulture));
        }

        public override bool IsIncrementOnly => this._Definition.IncrementOnly;

        public override string TypeName => "Integer";

        public override string StoredValueText => this._OriginalValue.ToString(CultureInfo.CurrentCulture);

        public override string ConstraintSummary => this.BuildConstraintSummary(
            this._Definition.MinValue == int.MinValue
                ? null
                : this._Definition.MinValue.ToString(CultureInfo.CurrentCulture),
            this._Definition.MaxValue == int.MaxValue
                ? null
                : this._Definition.MaxValue.ToString(CultureInfo.CurrentCulture),
            this._Definition.MaxChange > 0
                ? this._Definition.MaxChange.ToString(CultureInfo.CurrentCulture)
                : null);

        public int Value => this._PendingValue;

        protected override void Validate()
        {
            if (this.IsProtected == true)
            {
                this.ReportValidation(this.ProtectedReason, false);
                return;
            }

            if (int.TryParse(this.ValueText, NumberStyles.Integer, CultureInfo.CurrentCulture, out var parsed) == false)
            {
                this.ReportValidation("Not a whole number.", this.IsModified);
                return;
            }

            if (parsed < this._Definition.MinValue || parsed > this._Definition.MaxValue)
            {
                this.ReportValidation(
                    $"Must be between {this._Definition.MinValue} and {this._Definition.MaxValue}.",
                    this.IsModified);
                return;
            }

            if (this._Definition.IncrementOnly == true && parsed < this._OriginalValue)
            {
                this.ReportValidation("This stat can only increase.", this.IsModified);
                return;
            }

            // Steam's per-update limit on how far a stat may move "from one SetStat call to the
            // next", measured against the value Steam last gave us. Enforced only when the
            // schema actually set one: the parser defaults it to 0, and 0 means no limit
            // declared, not "no change permitted". Widened to long first so a large edit against
            // a value near int's range compares the real distance instead of an overflowed one.
            if (this._Definition.MaxChange > 0 &&
                Math.Abs((long)parsed - this._OriginalValue) > this._Definition.MaxChange)
            {
                this.ReportValidation(
                    $"This stat can change by at most {this._Definition.MaxChange} at a time.",
                    this.IsModified);
                return;
            }

            this._PendingValue = parsed;
            this.ReportValidation(null, parsed != this._OriginalValue);
        }

        internal override bool Store(Steam.ISteamStatsService steam)
        {
            this._SentValue = this._PendingValue;
            return steam.SetIntegerStat(this.Id, this._SentValue);
        }

        internal override bool RestoreStored(Steam.ISteamStatsService steam)
        {
            return steam.SetIntegerStat(this.Id, this._OriginalValue);
        }

        internal override void AcceptStored()
        {
            this._OriginalValue = this._SentValue;
            this.Validate();
            this.Raise(nameof(this.StoredValueText));
        }

        internal override void StageImportedValue(double value)
        {
            // Rounded to the nearest whole number, as an integer statistic can hold nothing else.
            // A value outside the range a long can even represent is passed through as it is
            // instead, so the editor's own validation rejects it with a message rather than an
            // out-of-range conversion quietly producing some unrelated number.
            this.ValueText = double.IsFinite(value) == true && Math.Abs(value) < long.MaxValue
                ? ((long)Math.Round(value)).ToString(CultureInfo.CurrentCulture)
                : value.ToString(CultureInfo.CurrentCulture);
        }

        internal override bool WouldChange(double value)
        {
            return double.IsFinite(value) == false ||
                   Math.Abs(value) >= long.MaxValue ||
                   (long)Math.Round(value) != this._PendingValue;
        }

        /// <summary>
        /// Refreshes this instance from a freshly read definition and value, so it can be
        /// reused across a reload instead of a new instance being constructed for the same
        /// statistic id.
        /// </summary>
        /// <remarks>
        /// Definition-derived fields (display name, permission, range, increment-only) always
        /// move to the fresh definition -- a redelivered schema can legitimately carry a
        /// different one, and a reused instance must not go on validating against what it was
        /// first constructed with. A pending edit is left exactly as typed; re-validating
        /// recomputes <see cref="StatViewModel.IsModified"/> and any range or increment-only
        /// error against the fresh definition and original rather than the ones it was last
        /// checked against. With nothing pending, the displayed text moves to mirror the fresh
        /// value, exactly as a newly constructed instance would have started out.
        /// </remarks>
        internal void RefreshOriginalValue(IntegerStatDefinition definition, int value)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            var hadPendingEdit = this.IsModified;

            this._Definition = definition;
            this.ApplyDefinition(definition);
            this._OriginalValue = value;

            if (hadPendingEdit == false)
            {
                this._PendingValue = value;
                this.SetInitialText(value.ToString(CultureInfo.CurrentCulture));
            }
            else
            {
                this.Validate();
            }

            this.Raise(
                nameof(this.DisplayName),
                nameof(this.Permission),
                nameof(this.IsProtected),
                nameof(this.Extra),
                nameof(this.StoredValueText),
                nameof(this.ConstraintSummary));
        }
    }

    public sealed class FloatStatViewModel : StatViewModel
    {
        private FloatStatDefinition _Definition;

        private float _OriginalValue;
        private float _PendingValue;
        private float _SentValue;

        public FloatStatViewModel(FloatStatDefinition definition, float value)
            : base(definition)
        {
            this._Definition = definition;
            this._OriginalValue = value;
            this._PendingValue = value;
            this._SentValue = value;
            this.SetInitialText(value.ToString(CultureInfo.CurrentCulture));
        }

        public override bool IsIncrementOnly => this._Definition.IncrementOnly;

        public override string TypeName => "Float";

        public override string StoredValueText => this._OriginalValue.ToString(CultureInfo.CurrentCulture);

        public override string ConstraintSummary => this.BuildConstraintSummary(
            this._Definition.MinValue == float.MinValue
                ? null
                : this._Definition.MinValue.ToString(CultureInfo.CurrentCulture),
            this._Definition.MaxValue == float.MaxValue
                ? null
                : this._Definition.MaxValue.ToString(CultureInfo.CurrentCulture),
            this._Definition.MaxChange > 0f
                ? this._Definition.MaxChange.ToString(CultureInfo.CurrentCulture)
                : null);

        public float Value => this._PendingValue;

        protected override void Validate()
        {
            if (this.IsProtected == true)
            {
                this.ReportValidation(this.ProtectedReason, false);
                return;
            }

            if (float.TryParse(this.ValueText, NumberStyles.Float, CultureInfo.CurrentCulture, out var parsed) == false)
            {
                this.ReportValidation("Not a number.", this.IsModified);
                return;
            }

            // Checked before the bounds, because they cannot be trusted to catch it: NaN compares
            // false against every limit below, so "NaN" -- which float.TryParse accepts -- passed
            // every one of them and would have been sent to Steam as a value. An infinity is only
            // caught by them while the schema's own limit on that side is finite.
            if (float.IsFinite(parsed) == false)
            {
                this.ReportValidation(
                    float.IsNaN(parsed) == true ? "Not a number." : "Must be a finite number.",
                    this.IsModified);
                return;
            }

            if (parsed < this._Definition.MinValue || parsed > this._Definition.MaxValue)
            {
                this.ReportValidation(
                    $"Must be between {this._Definition.MinValue} and {this._Definition.MaxValue}.",
                    this.IsModified);
                return;
            }

            if (this._Definition.IncrementOnly == true && parsed < this._OriginalValue)
            {
                this.ReportValidation("This stat can only increase.", this.IsModified);
                return;
            }

            // The same per-update limit the integer editor applies, and for the same reason.
            // No tolerance is added around the comparison: Steam's contract does not describe
            // one, and inventing a fudge factor here would quietly permit edits the schema does
            // not, which is the opposite of what this check is for.
            if (this._Definition.MaxChange > 0f &&
                Math.Abs(parsed - this._OriginalValue) > this._Definition.MaxChange)
            {
                this.ReportValidation(
                    $"This stat can change by at most {this._Definition.MaxChange} at a time.",
                    this.IsModified);
                return;
            }

            this._PendingValue = parsed;

            // Comparing floats exactly is right here: anything the user typed that round-trips
            // to the same value is not a modification.
            this.ReportValidation(null, parsed.Equals(this._OriginalValue) == false);
        }

        internal override bool Store(Steam.ISteamStatsService steam)
        {
            this._SentValue = this._PendingValue;
            return steam.SetFloatStat(this.Id, this._SentValue);
        }

        internal override bool RestoreStored(Steam.ISteamStatsService steam)
        {
            return steam.SetFloatStat(this.Id, this._OriginalValue);
        }

        internal override void AcceptStored()
        {
            this._OriginalValue = this._SentValue;
            this.Validate();
            this.Raise(nameof(this.StoredValueText));
        }

        internal override void StageImportedValue(double value)
        {
            // Narrowed to float first, which is all the statistic can hold, so the editor shows
            // the shortest text for that value rather than the double's longer expansion of it.
            this.ValueText = ((float)value).ToString(CultureInfo.CurrentCulture);
        }

        internal override bool WouldChange(double value)
        {
            return ((float)value).Equals(this._PendingValue) == false;
        }

        /// <summary>
        /// Refreshes this instance from a freshly read definition and value, so it can be
        /// reused across a reload instead of a new instance being constructed for the same
        /// statistic id.
        /// </summary>
        /// <remarks>
        /// Definition-derived fields (display name, permission, range, increment-only) always
        /// move to the fresh definition -- a redelivered schema can legitimately carry a
        /// different one, and a reused instance must not go on validating against what it was
        /// first constructed with. A pending edit is left exactly as typed; re-validating
        /// recomputes <see cref="StatViewModel.IsModified"/> and any range or increment-only
        /// error against the fresh definition and original rather than the ones it was last
        /// checked against. With nothing pending, the displayed text moves to mirror the fresh
        /// value, exactly as a newly constructed instance would have started out.
        /// </remarks>
        internal void RefreshOriginalValue(FloatStatDefinition definition, float value)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            var hadPendingEdit = this.IsModified;

            this._Definition = definition;
            this.ApplyDefinition(definition);
            this._OriginalValue = value;

            if (hadPendingEdit == false)
            {
                this._PendingValue = value;
                this.SetInitialText(value.ToString(CultureInfo.CurrentCulture));
            }
            else
            {
                this.Validate();
            }

            this.Raise(
                nameof(this.DisplayName),
                nameof(this.Permission),
                nameof(this.IsProtected),
                nameof(this.Extra),
                nameof(this.StoredValueText),
                nameof(this.ConstraintSummary));
        }
    }
}

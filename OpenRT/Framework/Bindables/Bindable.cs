using System;
using System.Collections.Generic;

namespace OpenRT.Framework.Bindables
{
    public interface IBindable
    {
        void UnbindAll();
        bool Disabled { get; set; }
    }

    public interface IBindable<T> : IBindable
    {
        T Value { get; set; }
        T Default { get; }
        bool IsDefault { get; }
        event Action<ValueChangedEvent<T>>? ValueChanged;
        void BindTo(Bindable<T> other);
        void UnbindFrom(Bindable<T> other);
    }

    public readonly struct ValueChangedEvent<T>
    {
        public readonly T OldValue;
        public readonly T NewValue;

        public ValueChangedEvent(T oldValue, T newValue)
        {
            OldValue = oldValue;
            NewValue = newValue;
        }
    }

    public class Bindable<T> : IBindable<T>
    {
        private T value;
        private T defaultValue;
        private bool disabled;
        private readonly HashSet<Bindable<T>> boundTo = new();

        public event Action<ValueChangedEvent<T>>? ValueChanged;
        public event Action<bool>? DisabledChanged;

        public Bindable(T defaultValue = default!)
        {
            this.defaultValue = defaultValue;
            value = defaultValue;
        }

        public virtual T Default
        {
            get => defaultValue;
            set
            {
                if (EqualityComparer<T>.Default.Equals(defaultValue, value)) return;
                defaultValue = value;
            }
        }

        public virtual T Value
        {
            get => value;
            set
            {
                if (disabled)
                    throw new InvalidOperationException("Cannot mutate a disabled Bindable.");

                if (EqualityComparer<T>.Default.Equals(this.value, value))
                    return;

                T old = this.value;
                this.value = value;

                TriggerValueChange(old, this.value, true);
            }
        }

        public bool Disabled
        {
            get => disabled;
            set
            {
                if (disabled == value) return;
                disabled = value;
                DisabledChanged?.Invoke(disabled);
                foreach (var b in boundTo)
                {
                    if (b.disabled != disabled)
                        b.Disabled = disabled;
                }
            }
        }

        public bool IsDefault => EqualityComparer<T>.Default.Equals(value, defaultValue);

        public void SetDefault() => Value = Default;

        public virtual void BindTo(Bindable<T> other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            if (boundTo.Contains(other)) return;

            boundTo.Add(other);
            other.boundTo.Add(this);

            Value = other.Value;
            Disabled = other.Disabled;
        }

        public virtual void UnbindFrom(Bindable<T> other)
        {
            if (other == null) return;
            boundTo.Remove(other);
            other.boundTo.Remove(this);
        }

        public virtual void UnbindAll()
        {
            foreach (var b in new List<Bindable<T>>(boundTo))
            {
                UnbindFrom(b);
            }
            ValueChanged = null;
            DisabledChanged = null;
        }

        public virtual Bindable<T> GetBoundCopy()
        {
            var copy = new Bindable<T>(Default);
            copy.BindTo(this);
            return copy;
        }

        protected void TriggerValueChange(T oldValue, T newValue, bool propagateToBound)
        {
            ValueChanged?.Invoke(new ValueChangedEvent<T>(oldValue, newValue));

            if (propagateToBound)
            {
                foreach (var b in boundTo)
                {
                    if (!EqualityComparer<T>.Default.Equals(b.value, newValue))
                    {
                        b.value = newValue;
                        b.TriggerValueChange(oldValue, newValue, false);
                    }
                }
            }
        }
    }

    public class BindableNumber<T> : Bindable<T> where T : struct, IComparable<T>, IEquatable<T>
    {
        public T MinValue { get; set; }
        public T MaxValue { get; set; }
        public T Precision { get; set; }

        public BindableNumber(T defaultValue = default, T min = default, T max = default, T precision = default)
            : base(defaultValue)
        {
            MinValue = min;
            MaxValue = max;
            Precision = precision;
        }

        public override T Value
        {
            get => base.Value;
            set
            {
                T clamped = Clamp(value, MinValue, MaxValue);
                base.Value = clamped;
            }
        }

        private static T Clamp(T val, T min, T max)
        {
            if (val.CompareTo(min) < 0) return min;
            if (val.CompareTo(max) > 0) return max;
            return val;
        }
    }

    public class BindableDouble : BindableNumber<double>
    {
        public BindableDouble(double defaultValue = 0, double min = double.MinValue, double max = double.MaxValue, double precision = 0)
            : base(defaultValue, min, max, precision) { }
    }

    public class BindableFloat : BindableNumber<float>
    {
        public BindableFloat(float defaultValue = 0, float min = float.MinValue, float max = float.MaxValue, float precision = 0)
            : base(defaultValue, min, max, precision) { }
    }

    public class BindableInt : BindableNumber<int>
    {
        public BindableInt(int defaultValue = 0, int min = int.MinValue, int max = int.MaxValue, int precision = 1)
            : base(defaultValue, min, max, precision) { }
    }

    public class BindableBool : Bindable<bool>
    {
        public BindableBool(bool defaultValue = false) : base(defaultValue) { }

        public void Toggle() => Value = !Value;
    }
}

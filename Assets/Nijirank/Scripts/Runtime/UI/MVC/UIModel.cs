using System;
using System.Collections.Generic;

namespace Nijirank.UI
{
    public abstract class UIModel
    {
        public event Action Changed;

        protected bool Set<T>(ref T field, T value)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            NotifyChanged();
            return true;
        }

        protected void NotifyChanged() => Changed?.Invoke();
    }
}

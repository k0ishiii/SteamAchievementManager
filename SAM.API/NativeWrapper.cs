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
using System.Runtime.InteropServices;

namespace SAM.API
{
    public abstract class NativeWrapper<TNativeFunctions> : INativeWrapper
    {
        protected IntPtr ObjectAddress;
        protected TNativeFunctions Functions;

        public override string ToString()
        {
            return $"Steam Interface<{typeof(TNativeFunctions)}> #{this.ObjectAddress.ToInt32():X8}";
        }

        public void SetupFunctions(IntPtr objectAddress)
        {
            // Steam answers an interface version it does not provide with a null pointer.
            // Reading a vtable through it would surface as a NullReferenceException from deep
            // inside marshalling, which says nothing about what actually went wrong.
            if (objectAddress == IntPtr.Zero)
            {
                throw new ArgumentException("Steam did not provide this interface.", nameof(objectAddress));
            }

            this.ObjectAddress = objectAddress;

            var iface = (NativeClass)Marshal.PtrToStructure(
                this.ObjectAddress,
                typeof(NativeClass));

            this.Functions = (TNativeFunctions)Marshal.PtrToStructure(
                iface.VirtualTable,
                typeof(TNativeFunctions));
        }

        /// <summary>
        /// Marshalled delegates, keyed by the function they call <em>and</em> the signature they
        /// call it with.
        /// </summary>
        /// <remarks>
        /// Keyed by the pointer alone, two vtable slots sharing one implementation -- which the
        /// linker's identical-code folding produces routinely for small stubs -- would hand the
        /// second caller the first caller's delegate, of a different type, and the cast in
        /// <see cref="GetFunction{TDelegate}"/> would throw.
        /// </remarks>
        private readonly Dictionary<(IntPtr Pointer, Type Signature), Delegate> _FunctionCache = new();

        protected Delegate GetDelegate<TDelegate>(IntPtr pointer)
        {
            var key = (pointer, typeof(TDelegate));
            if (this._FunctionCache.TryGetValue(key, out var function) == false)
            {
                function = Marshal.GetDelegateForFunctionPointer(pointer, typeof(TDelegate));
                this._FunctionCache[key] = function;
            }
            return function;
        }

        protected TDelegate GetFunction<TDelegate>(IntPtr pointer)
            where TDelegate : class
        {
            return (TDelegate)((object)this.GetDelegate<TDelegate>(pointer));
        }
    }
}

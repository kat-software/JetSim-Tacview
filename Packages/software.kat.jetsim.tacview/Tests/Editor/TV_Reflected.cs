
using System;
using System.Collections.Generic;
using System.Reflection;

using NUnit.Framework;
using UnityEngine;

using Object = UnityEngine.Object;

namespace KatSoftware.JetSim.Tacview.Editor.Tests
{
    /// <summary>
    /// Drives the runtime's behaviours as plain C# in edit mode, by reflection, as the runtime's internals and private
    /// fields aren't visible to the tests.
    /// </summary>
    internal static class TV_Reflected
    {
        private const string _RUNTIME = "KatSoftware.JetSim.Tacview.Runtime";
        private const BindingFlags _ANY = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>A runtime behaviour on a new object, which goes in made so the test can destroy it.</summary>
        internal static Component Make(string type, List<Object> made)
        {
            Type found = Type.GetType(_RUNTIME + "." + type + ", " + _RUNTIME);
            Assert.IsNotNull(found, type + " wasn't found in " + _RUNTIME + ".");
            var holder = new GameObject(type);
            made.Add(holder);
            return holder.AddComponent(found);
        }

        internal static void Set(Component target, string name, object value) => Field(target, name).SetValue(target, value);

        internal static T Get<T>(Component target, string name) => (T)Field(target, name).GetValue(target);

        internal static object Call(Component target, string name, params object[] arguments)
        {
            MethodInfo method = target.GetType().GetMethod(name, _ANY);
            Assert.IsNotNull(method, target.GetType().Name + "." + name + " wasn't found.");
            return method.Invoke(target, arguments);
        }

        internal static T Property<T>(Component target, string name)
        {
            PropertyInfo property = target.GetType().GetProperty(name, _ANY);
            Assert.IsNotNull(property, target.GetType().Name + "." + name + " wasn't found.");
            return (T)property.GetValue(target);
        }

        private static FieldInfo Field(Component target, string name)
        {
            FieldInfo field = target.GetType().GetField(name, _ANY);
            Assert.IsNotNull(field, target.GetType().Name + "." + name + " wasn't found.");
            return field;
        }
    }
}

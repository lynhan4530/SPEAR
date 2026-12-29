using System;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;
using SeaPower;

namespace SPEAR.QA
{
    internal static class ProbeHelpers
    {
        internal const BindingFlags AnyFlags =
            BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        internal static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Ignore,
            Converters = { new StringEnumConverter() }
        };

        internal static Assembly FindSpearGameAssembly()
        {
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Assembly asm = assemblies[i];
                if (asm != null && !asm.IsDynamic &&
                    string.Equals(asm.GetName().Name, "SPEAR.Game", StringComparison.OrdinalIgnoreCase))
                {
                    return asm;
                }
            }
            return null;
        }

        internal static object GetMember(object instance, string name)
        {
            if (instance == null) return null;
            Type type = instance.GetType();
            FieldInfo field = type.GetField(name, AnyFlags);
            if (field != null) return field.GetValue(instance);
            PropertyInfo prop = type.GetProperty(name, AnyFlags);
            return prop?.GetValue(instance);
        }

        internal static object GetStaticMember(Type type, string name)
        {
            if (type == null) return null;
            FieldInfo field = type.GetField(name, AnyFlags);
            if (field != null) return field.GetValue(null);
            PropertyInfo prop = type.GetProperty(name, AnyFlags);
            return prop?.GetValue(null);
        }

        internal static int GetStaticInt(Type type, string name)
        {
            object v = GetStaticMember(type, name);
            return v != null ? Convert.ToInt32(v) : 0;
        }

        internal static bool GetStaticBool(Type type, string name)
        {
            return GetStaticMember(type, name) is bool b && b;
        }

        internal static int GetInt(object instance, string name)
        {
            object v = GetMember(instance, name);
            return v != null ? Convert.ToInt32(v) : 0;
        }

        internal static float GetFloat(object instance, string name)
        {
            object v = GetMember(instance, name);
            return v != null ? Convert.ToSingle(v) : 0f;
        }

        internal static double GetDouble(object instance, string name)
        {
            object v = GetMember(instance, name);
            return v != null ? Convert.ToDouble(v) : 0.0;
        }

        internal static bool GetBool(object instance, string name)
        {
            return GetMember(instance, name) is bool b && b;
        }

        internal static string GetString(object instance, string name)
        {
            return GetMember(instance, name)?.ToString() ?? string.Empty;
        }

        internal static int CountEnumerable(object maybeCollection)
        {
            if (maybeCollection is System.Collections.ICollection col)
                return col.Count;
            return 0;
        }

        internal static MethodInfo FindStaticMethod(Type type, string name, int paramCount)
        {
            if (type == null) return null;
            MethodInfo[] methods = type.GetMethods(AnyFlags);
            for (int i = 0; i < methods.Length; i++)
            {
                if (methods[i].Name == name && methods[i].GetParameters().Length == paramCount)
                    return methods[i];
            }
            return null;
        }

        internal static ObjectBase FindUnitOrThrow(int? unitId, string unitName, string role)
        {
            ObjectBase unit = FindUnit(unitId, unitName);
            if (unit != null)
                return unit;
            throw new InvalidOperationException($"Could not find {role} unit (id={unitId?.ToString() ?? "null"}, name='{unitName ?? ""}').");
        }

        internal static ObjectBase FindUnit(int? unitId, string unitName)
        {
            if (!Singleton<ObjectsManager>.InstanceExists())
                return null;
            List<ObjectBase> all = Singleton<ObjectsManager>.Instance._listOfAllUnits;
            if (all == null)
                return null;

            if (unitId.HasValue)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i] != null && all[i].UniqueID == unitId.Value)
                        return all[i];
                }
            }

            if (string.IsNullOrWhiteSpace(unitName))
                return null;

            string q = unitName.Trim();
            int occurrenceIndex = -1;
            int hashIdx = q.LastIndexOf('#');
            if (hashIdx > 0 && hashIdx < q.Length - 1 &&
                int.TryParse(q.Substring(hashIdx + 1), out int parsedOneBased) &&
                parsedOneBased >= 1)
            {
                occurrenceIndex = parsedOneBased - 1;
                q = q.Substring(0, hashIdx).Trim();
            }

            if (occurrenceIndex >= 0)
            {
                var exact = new List<ObjectBase>();
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i] != null && MatchesExact(all[i], q))
                        exact.Add(all[i]);
                }
                if (occurrenceIndex < exact.Count) return exact[occurrenceIndex];

                var sub = new List<ObjectBase>();
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i] != null && MatchesSubstring(all[i], q))
                        sub.Add(all[i]);
                }
                return occurrenceIndex < sub.Count ? sub[occurrenceIndex] : null;
            }

            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] != null && MatchesExact(all[i], q))
                    return all[i];
            }
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] != null && MatchesSubstring(all[i], q))
                    return all[i];
            }
            return null;
        }

        private static bool MatchesExact(ObjectBase u, string q)
        {
            return string.Equals(u.DisplayNameShort, q, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(u.Name?.Value, q, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(u.name, q, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(u._obp?._objectIniName, q, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(u._obp?._natoClassName, q, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(u._obp?._className, q, StringComparison.OrdinalIgnoreCase);
        }

        private static bool MatchesSubstring(ObjectBase u, string q)
        {
            return (u.DisplayNameShort != null && u.DisplayNameShort.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                   (u.Name?.Value != null && u.Name.Value.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                   (u._obp?._objectIniName != null && u._obp._objectIniName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                   (u._obp?._natoClassName != null && u._obp._natoClassName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                   (u._obp?._className != null && u._obp._className.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
        }
    }

    internal sealed class UnitQueryPayload
    {
        public int? UnitId { get; set; }
        public string UnitName { get; set; }
        public bool Compact { get; set; } = true;
    }
}

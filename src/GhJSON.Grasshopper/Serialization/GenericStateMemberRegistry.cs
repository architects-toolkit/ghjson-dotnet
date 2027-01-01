/*
 * GhJSON - JSON format for Grasshopper definitions
 * Copyright (C) 2026-2027 Marc Roca Musach
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Grasshopper.Kernel.Types;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace GhJSON.Grasshopper.Serialization
{
    /// <summary>
    /// Registry of explicit generic-state member contracts, keyed by concrete
    /// document object type. Registration is opt-in: a type without registered
    /// members captures no <c>gh.generic.state</c> payload at all. Third-party
    /// hosts can register contracts for their own component types through
    /// <see cref="Register"/>; the built-in contracts cover the multi-dimensional
    /// slider, control knob, digit scroller, geometry pipeline, trigger and
    /// image sampler, plus
    /// late-bound member contracts for component-library objects that are not
    /// referenced at compile time (Expression, Calendar, Data Input, Data
    /// Output) and for third-party plugins (MetaHopper, Galapagos, Human,
    /// HumanUI, LunchBox, LunchBoxML).
    /// </summary>
    internal static class GenericStateMemberRegistry
    {
        private static readonly object SyncRoot = new object();
        private static readonly Dictionary<Type, IReadOnlyList<GenericStateMember>> MembersByType =
            new Dictionary<Type, IReadOnlyList<GenericStateMember>>();
        private static bool _initialized;

        /// <summary>
        /// The digit scroller mirrors the live value into a private
        /// <c>m_currentValue</c> field; the public <c>Scroller.Value</c> setter
        /// does not propagate to it (no event wiring on detached objects), so
        /// the restore delegate writes both sinks.
        /// </summary>
        private static readonly FieldInfo? DigitScrollerCurrentValueField =
            typeof(GH_DigitScroller).GetField("m_currentValue", BindingFlags.NonPublic | BindingFlags.Instance);

        /// <summary>
        /// The scroller widget keeps its digit cells in a private
        /// <c>m_number</c> field of type <c>GH_DigitNumber</c>. Its
        /// <c>Value</c> property is display-symmetric while
        /// <c>Scroller.Value</c> is not: the getter interprets the raw digit
        /// buffer (what the native archive stores and the component emits)
        /// but the setter re-interprets its input as a display value, so a
        /// raw round-trip would corrupt decimals. Both accessors are
        /// culture-sensitive (see <see cref="DigitScrollerPrimaryDigitsProperty"/>).
        /// </summary>
        private static readonly FieldInfo? DigitScrollerNumberField =
            typeof(GH_DigitScroller).GetProperty("Scroller")?.PropertyType.GetField(
                "m_number", BindingFlags.NonPublic | BindingFlags.Instance);

        /// <summary>
        /// The digit cells themselves are the culture-free ground truth for the
        /// raw buffer: <c>GH_DigitNumber.Value</c> parses the joined cells with
        /// <see cref="CultureInfo.CurrentCulture"/> (a VB-compiled static
        /// picture format), so under locales where <c>.</c> is a group
        /// separator the raw buffer misreads (<c>77.500</c> becomes
        /// <c>77500</c>) and under <c>en-US</c> it reads as the display value.
        /// Reading <c>PrimaryDigits</c>/<c>PrimaryPositive</c> directly makes
        /// the captured payload identical in every locale.
        /// </summary>
        private static readonly PropertyInfo? DigitScrollerPrimaryDigitsProperty =
            DigitScrollerNumberField?.FieldType.GetProperty("PrimaryDigits");

        /// <summary>The <c>GH_DigitNumber.PrimaryPositive</c> sign flag (see <see cref="DigitScrollerPrimaryDigitsProperty"/>).</summary>
        private static readonly PropertyInfo? DigitScrollerPrimaryPositiveProperty =
            DigitScrollerNumberField?.FieldType.GetProperty("PrimaryPositive");

        /// <summary>
        /// The Image Sampler keeps its file-watcher auto-update flag in the
        /// private <c>m_autoUpdate</c> field. The public
        /// <c>ImageAutoUpdate</c> setter additionally rebuilds the file
        /// watcher — which requires the Rhino C++ runtime — while the native
        /// <c>Read()</c> writes the field directly, so the contract restores
        /// through the field sink instead of the property.
        /// </summary>
        private static readonly FieldInfo? ImageSamplerAutoUpdateField =
            typeof(GH_ImageSampler).GetField("m_autoUpdate", BindingFlags.NonPublic | BindingFlags.Instance);

        /// <summary>
        /// Registers (or replaces) the member contract for a document object type.
        /// Member order is preserved and defines serialization and restore order.
        /// </summary>
        /// <param name="componentType">The concrete document object type.</param>
        /// <param name="members">The ordered member contract; must not be empty.</param>
        internal static void Register(Type componentType, IReadOnlyList<GenericStateMember> members)
        {
            if (componentType == null || members == null || members.Count == 0)
            {
                return;
            }

            EnsureInitialized();
            RegisterCore(componentType, members);
        }

        /// <summary>
        /// Looks up the member contract for <paramref name="componentType"/>,
        /// walking base types so a contract registered on a base class also
        /// applies to derived document objects.
        /// </summary>
        /// <param name="componentType">The concrete document object type.</param>
        /// <param name="members">The registered members in contract order.</param>
        /// <returns><see langword="true"/> when a contract exists.</returns>
        internal static bool TryGetMembers(Type componentType, out IReadOnlyList<GenericStateMember> members)
        {
            EnsureInitialized();
            lock (SyncRoot)
            {
                for (var type = componentType; type != null; type = type.BaseType)
                {
                    if (MembersByType.TryGetValue(type, out members!))
                    {
                        return true;
                    }
                }
            }

            members = Array.Empty<GenericStateMember>();
            return false;
        }

        private static void EnsureInitialized()
        {
            if (_initialized)
            {
                return;
            }

            lock (SyncRoot)
            {
                if (_initialized)
                {
                    return;
                }

                RegisterBuiltInContracts();
                _initialized = true;
            }
        }

        /// <summary>
        /// Built-in contracts. Only types whose writable state has been verified
        /// against the installed Grasshopper API are registered; order matters —
        /// members serialize and restore in the declared sequence. Contracts
        /// that target component-library types which are not compile-time
        /// references are registered late-bound and silently skipped when the
        /// owning assembly is not loaded.
        /// </summary>
        private static void RegisterBuiltInContracts()
        {
            RegisterCore(typeof(GH_MultiDimensionalSlider), BuiltInSliderMembers());
            RegisterCore(typeof(GH_DialKnob), BuiltInDialKnobMembers());
            RegisterCore(typeof(GH_DigitScroller), BuiltInDigitScrollerMembers());
            RegisterCore(typeof(GH_GeometryPipeline), BuiltInGeometryPipelineMembers());
            RegisterCore(typeof(GH_Timer), BuiltInTimerMembers());
            RegisterCore(typeof(GH_ImageSampler), BuiltInImageSamplerMembers());

            // Late-bound contracts: these types live in component-library
            // assemblies (MathComponents.gha, IOComponents.gha) that are not
            // compile-time references. Registration resolves the CLR type
            // from the loaded AppDomain and is a no-op when it is absent.
            RegisterLateBoundPropertyContract(
                "MathComponents.ExpressionComponents.Component_Expression",
                ("Expression", typeof(string)));
            RegisterLateBoundPropertyContract(
                "MathComponents.TimeComponents.CalendarObject",
                ("LocalDate", typeof(DateTime)));
            RegisterLateBoundDataInputContract();
            RegisterLateBoundPropertyContract(
                "IOComponents.DataIO.DataOutputComponent",
                ("Destination", typeof(string)));
            RegisterLateBoundFitnessLandscapeContract();

            // MetaHopper (metahopper_0.gha, third-party): the select-button
            // family is covered by the dedicated metahopper.selection handler; these
            // two companions have plain persisted members.
            RegisterLateBoundGroupTogglerContract();
            RegisterLateBoundPropertyContract(
                "MetaHopper.InputNameComponent",
                ("HasNameParameter", typeof(bool)));

            // Human (human.gha, third-party): the plugin's own value-list
            // params are covered by the dedicated human.valuelist handler; these
            // contracts cover the remaining verified persisted members.
            // Capture reads the public property where the native Write() does;
            // restore writes the same sink the native Read() uses — the private
            // backing field for most members — followed by the plugin's own
            // menu/message resync hook. The PreviouslyBakedGuids/GuidsToDelete
            // Rhino-object references on the bake components are session-local
            // and intentionally excluded.
            RegisterHumanContracts();

            // HumanUI (HumanUI.gha, third-party): simple persisted fields only —
            // plugin enums and booleans across the element/window components.
            // The LaunchWindow contract covers the derived
            // CreateTransparentWindow_Component through the base-type walk.
            // SaveElementState_Component is deliberately excluded: its state
            // dictionary is keyed by live WPF element instance GUIDs —
            // session-local references that cannot resolve on restore.
            RegisterHumanUiContracts();

            // LunchBox (LunchBox.gha, third-party): one persisted mode member
            // per component — string mode fields whose private Enable*/Assign
            // hooks derive the mirrored state, and the DataStruct row/column
            // flag with its _asColumns/_dataStruct mirror.
            RegisterLunchBoxContracts();

            // LunchBoxML (LunchBoxML.gha, third-party): the normalize node
            // fields, the column-names list (which rebuilds output params
            // through UpdateParamNames) and the three enum mode params.
            // Public menu-mirror fields (NormalizeModeInt, Refresh, etc.) are
            // not persisted natively and stay excluded.
            RegisterLunchBoxMlContracts();

            // Ladybug Tools (Ladybug.Grasshopper.gha, third-party): the
            // compiled utility .gha hosts four components; only the image
            // viewer persists custom state — three public fields the native
            // Write() emits as 'scale'/'DisableClickable'/'SaveImgWithCoords'.
            // The native Read() has a bug that restores 'SaveImgWithCoords'
            // into the DisableClickable field; the contract restores the
            // semantic field instead so the flag round-trips.
            RegisterLateBoundContract(
                "LadybugGrasshopper.Ladybug_ImageViewer",
                new[]
                {
                    LateBoundMemberSpec.Field("Scale", "Scale", typeof(double)),
                    LateBoundMemberSpec.Field("DisableClickable", "DisableClickable", typeof(bool)),
                    LateBoundMemberSpec.Field("SaveImgWithCoords", "ifSaveThis", typeof(bool)),
                });

            // Weaverbird (Weaverbird.Gh.CommonSdk.gha, third-party): the only
            // custom persisted state across the plugin is the SubD family's
            // dynamic-preview restraint — a private field of a nested enum
            // type whose member names carry the meaning. Detected by shape so
            // the contract survives Weaverbird's renaming of the field itself.
            RegisterLateBoundContract(
                "WeaverbirdBeakCommon.ISubDBaseComponent",
                BuildWeaverbirdDynamicPreviewMembers);
        }

        /// <summary>
        /// Writes a contract without triggering initialization, so built-in
        /// registration cannot recurse through <see cref="EnsureInitialized"/>.
        /// </summary>
        private static void RegisterCore(Type componentType, IReadOnlyList<GenericStateMember> members)
        {
            lock (SyncRoot)
            {
                MembersByType[componentType] = members.ToList();
            }
        }

        /// <summary>
        /// Registers a contract whose members map one-to-one onto public
        /// read/write properties of a type that is not a compile-time
        /// reference. The CLR type is resolved from the assemblies already
        /// loaded in the AppDomain; when the type or any declared property is
        /// missing, the contract is skipped instead of producing a partial or
        /// guessed member set.
        /// </summary>
        /// <param name="fullTypeName">The full CLR type name (e.g.
        /// <c>MathComponents.TimeComponents.CalendarObject</c>).</param>
        /// <param name="memberSpecs">Ordered (property name, expected value
        /// type) pairs; every property must be public read/write and match the
        /// declared type.</param>
        private static void RegisterLateBoundPropertyContract(
            string fullTypeName,
            params (string PropertyName, Type ValueType)[] memberSpecs)
        {
            try
            {
                var resolved = ResolveLateBoundType(fullTypeName);
                if (resolved == null)
                {
                    return;
                }

                var members = new List<GenericStateMember>(memberSpecs.Length);
                foreach (var (propertyName, valueType) in memberSpecs)
                {
                    var property = resolved.GetProperty(
                        propertyName,
                        BindingFlags.Public | BindingFlags.Instance);
                    if (property == null ||
                        !property.CanRead ||
                        property.GetSetMethod() == null ||
                        property.PropertyType != valueType)
                    {
                        // An unverified member aborts the whole contract: a
                        // partial contract would capture a state that cannot be
                        // fully restored.
                        return;
                    }

                    members.Add(new GenericStateMember(
                        property.Name,
                        property.PropertyType,
                        obj => property.GetValue(obj),
                        (obj, value) => property.SetValue(obj, value)));
                }

                if (members.Count > 0)
                {
                    RegisterCore(resolved, members);
                }
            }
            catch
            {
                // Late-bound registration must never break object handling.
            }
        }

        /// <summary>
        /// Resolves a component-library CLR type from the assemblies already
        /// loaded in the AppDomain. Returns <see langword="null"/> when the
        /// type is absent or is not a document object — late-bound contracts
        /// never load assemblies and never guess.
        /// </summary>
        private static Type? ResolveLateBoundType(string fullTypeName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var resolved = assembly.GetType(fullTypeName, throwOnError: false);
                if (resolved != null)
                {
                    return typeof(IGH_DocumentObject).IsAssignableFrom(resolved) ? resolved : null;
                }
            }

            return null;
        }

        /// <summary>
        /// Builds the Data Input (<c>IOComponents.DataIO.DataInputComponent</c>)
        /// member contract against a resolved type. <c>SourceFile</c> is the
        /// <c>.ghdata</c> path the component watches and reads (the native
        /// archive persists it as <c>Destination</c> + <c>RelativePath</c>,
        /// with the relative flag derived by the setter). <c>DelayOnSourceChange</c>
        /// is the file-watcher debounce (native <c>UpdateDelay</c>): the codec
        /// has no <see cref="TimeSpan"/> mapping, so it travels as
        /// <c>DelayOnSourceChangeTicks</c>. Returns <see langword="null"/> when
        /// either property is missing or has an unexpected shape — a partial
        /// contract would capture state it cannot fully restore. Internal for
        /// tests, which exercise the delegates on a stand-in type.
        /// </summary>
        /// <param name="resolved">The component type carrying the properties.</param>
        internal static IReadOnlyList<GenericStateMember>? BuildDataInputMembers(Type resolved)
        {
            var sourceFile = resolved.GetProperty(
                "SourceFile",
                BindingFlags.Public | BindingFlags.Instance);
            var delay = resolved.GetProperty(
                "DelayOnSourceChange",
                BindingFlags.Public | BindingFlags.Instance);
            if (sourceFile == null ||
                sourceFile.PropertyType != typeof(string) ||
                !sourceFile.CanRead ||
                sourceFile.GetSetMethod() == null ||
                delay == null ||
                delay.PropertyType != typeof(TimeSpan) ||
                !delay.CanRead ||
                delay.GetSetMethod() == null)
            {
                return null;
            }

            return new[]
            {
                new GenericStateMember(
                    sourceFile.Name,
                    typeof(string),
                    obj => (string?)sourceFile.GetValue(obj),
                    (obj, value) => sourceFile.SetValue(obj, value)),
                new GenericStateMember(
                    "DelayOnSourceChangeTicks",
                    typeof(long),
                    obj => ((TimeSpan)delay.GetValue(obj)!).Ticks,
                    (obj, value) => delay.SetValue(obj, TimeSpan.FromTicks((long)value!))),
            };
        }

        /// <summary>
        /// Builds the Fitness Landscape (<c>GalapagosComponents.GalapagosFitnessLandscape</c>,
        /// in GalapagosComponents.gha) member contract against a resolved type.
        /// The component's persisted state is three private fields — the native
        /// <c>Write()</c> emits <c>ColourMode</c>, <c>ContourMode</c> and
        /// <c>Remap</c> items from <c>_colourMode</c>/<c>_contourMode</c>/
        /// <c>_RemapLandscape</c>; the private enums serialize as name strings
        /// through the shared member codec. The computed
        /// <c>_contours</c>/<c>_peaks</c> run data is intentionally excluded.
        /// Returns <see langword="null"/> when the field surface does not match
        /// — never a partial contract. Internal for tests, which exercise the
        /// delegates on a stand-in type.
        /// </summary>
        /// <param name="resolved">The component type carrying the fields.</param>
        internal static IReadOnlyList<GenericStateMember>? BuildFitnessLandscapeMembers(Type resolved)
        {
            var colourMode = resolved.GetField("_colourMode", BindingFlags.NonPublic | BindingFlags.Instance);
            var contourMode = resolved.GetField("_contourMode", BindingFlags.NonPublic | BindingFlags.Instance);
            var remap = resolved.GetField("_RemapLandscape", BindingFlags.NonPublic | BindingFlags.Instance);
            if (colourMode == null || !colourMode.FieldType.IsEnum ||
                contourMode == null || !contourMode.FieldType.IsEnum ||
                remap == null || remap.FieldType != typeof(bool))
            {
                return null;
            }

            return new[]
            {
                new GenericStateMember(
                    "ColourMode",
                    colourMode.FieldType,
                    obj => colourMode.GetValue(obj),
                    (obj, value) => colourMode.SetValue(obj, value)),
                new GenericStateMember(
                    "ContourMode",
                    contourMode.FieldType,
                    obj => contourMode.GetValue(obj),
                    (obj, value) => contourMode.SetValue(obj, value)),
                new GenericStateMember(
                    "Remap",
                    typeof(bool),
                    obj => remap.GetValue(obj),
                    (obj, value) => remap.SetValue(obj, value)),
            };
        }

        /// <summary>
        /// Registers the Fitness Landscape contract when
        /// GalapagosComponents.gha is loaded; a no-op otherwise.
        /// </summary>
        private static void RegisterLateBoundFitnessLandscapeContract()
        {
            try
            {
                var resolved = ResolveLateBoundType("GalapagosComponents.GalapagosFitnessLandscape");
                var members = resolved == null ? null : BuildFitnessLandscapeMembers(resolved);
                if (resolved != null && members != null)
                {
                    RegisterCore(resolved, members);
                }
            }
            catch
            {
                // Late-bound registration must never break object handling.
            }
        }

        /// <summary>
        /// Builds the MetaHopper GroupToggler
        /// (<c>MetaHopper.GroupToggler</c>, a <c>SingleButtonParam</c> canvas
        /// param in metahopper_0.gha) member contract against a resolved type.
        /// The persisted state is three internal boolean fields — the native
        /// <c>Write()</c> emits <c>Enabled</c>/<c>ToggleVisible</c>/
        /// <c>ToggleActive</c> items in that order. Its native <c>Read()</c>
        /// uses strict <c>GetBoolean</c>, so a sparse-chunk replay would
        /// throw — the contract writes the fields directly, and the
        /// <c>Enabled</c> member also invokes the private
        /// <c>updateAttributes</c> hook the native read runs to resync the
        /// button attributes (guarded: it dereferences
        /// <c>m_attributes</c>, which is null before attributes exist).
        /// Returns <see langword="null"/> when the field surface does not
        /// match — never a partial contract. Internal for tests, which
        /// exercise the delegates on a stand-in type.
        /// </summary>
        /// <param name="resolved">The component type carrying the fields.</param>
        internal static IReadOnlyList<GenericStateMember>? BuildGroupTogglerMembers(Type resolved)
        {
            var enabled = resolved.GetField("enabled", BindingFlags.NonPublic | BindingFlags.Instance);
            var toggleVisible = resolved.GetField("toggleVisible", BindingFlags.NonPublic | BindingFlags.Instance);
            var toggleActive = resolved.GetField("toggleActive", BindingFlags.NonPublic | BindingFlags.Instance);
            if (enabled == null || enabled.FieldType != typeof(bool) ||
                toggleVisible == null || toggleVisible.FieldType != typeof(bool) ||
                toggleActive == null || toggleActive.FieldType != typeof(bool))
            {
                return null;
            }

            var updateAttributes = resolved.GetMethod(
                "updateAttributes",
                BindingFlags.NonPublic | BindingFlags.Instance,
                binder: null,
                types: Type.EmptyTypes,
                modifiers: null);

            return new[]
            {
                new GenericStateMember(
                    "Enabled",
                    typeof(bool),
                    obj => enabled.GetValue(obj),
                    (obj, value) =>
                    {
                        enabled.SetValue(obj, value);
                        if (updateAttributes != null && obj.Attributes != null)
                        {
                            try
                            {
                                updateAttributes.Invoke(obj, null);
                            }
                            catch
                            {
                                // Attribute resync is cosmetic until the next
                                // redraw; never fail the member write over it.
                            }
                        }
                    }),
                new GenericStateMember(
                    "ToggleVisible",
                    typeof(bool),
                    obj => toggleVisible.GetValue(obj),
                    (obj, value) => toggleVisible.SetValue(obj, value)),
                new GenericStateMember(
                    "ToggleActive",
                    typeof(bool),
                    obj => toggleActive.GetValue(obj),
                    (obj, value) => toggleActive.SetValue(obj, value)),
            };
        }

        /// <summary>
        /// Registers the GroupToggler contract when metahopper_0.gha is
        /// loaded; a no-op otherwise.
        /// </summary>
        private static void RegisterLateBoundGroupTogglerContract()
        {
            try
            {
                var resolved = ResolveLateBoundType("MetaHopper.GroupToggler");
                var members = resolved == null ? null : BuildGroupTogglerMembers(resolved);
                if (resolved != null && members != null)
                {
                    RegisterCore(resolved, members);
                }
            }
            catch
            {
                // Late-bound registration must never break object handling.
            }
        }

        /// <summary>
        /// Registers the Data Input contract when IOComponents.gha is loaded;
        /// a no-op otherwise.
        /// </summary>
        private static void RegisterLateBoundDataInputContract()
        {
            try
            {
                var resolved = ResolveLateBoundType("IOComponents.DataIO.DataInputComponent");
                var members = resolved == null ? null : BuildDataInputMembers(resolved);
                if (resolved != null && members != null)
                {
                    RegisterCore(resolved, members);
                }
            }
            catch
            {
                // Late-bound registration must never break object handling.
            }
        }

        /// <summary>
        /// One member of a late-bound contract: a JSON member name plus its
        /// capture source and restore sink. Capture reads a public property or
        /// an instance field; restore writes a public property setter or the
        /// field — mirroring whatever the native <c>Read()</c> uses.
        /// </summary>
        internal readonly struct LateBoundMemberSpec
        {
            private LateBoundMemberSpec(
                string memberName,
                string? captureProp,
                string? captureField,
                string? restoreProp,
                string? restoreField,
                Type? expected)
            {
                this.MemberName = memberName;
                this.CaptureProp = captureProp;
                this.CaptureField = captureField;
                this.RestoreProp = restoreProp;
                this.RestoreField = restoreField;
                this.Expected = expected;
            }

            /// <summary>The member key inside the properties object.</summary>
            internal string MemberName { get; }

            /// <summary>Public property used for capture (null → capture field).</summary>
            internal string? CaptureProp { get; }

            /// <summary>Instance field used for capture (any visibility, base-chain walk).</summary>
            internal string? CaptureField { get; }

            /// <summary>Public property setter used for restore (null → restore field).</summary>
            internal string? RestoreProp { get; }

            /// <summary>Instance field written on restore (any visibility, base-chain walk).</summary>
            internal string? RestoreField { get; }

            /// <summary>Expected member type; null requires an enum-typed member.</summary>
            internal Type? Expected { get; }

            /// <summary>Read and write through a public get/set property.</summary>
            internal static LateBoundMemberSpec Prop(string memberName, string propName, Type? expected)
            {
                return new LateBoundMemberSpec(memberName, propName, null, propName, null, expected);
            }

            /// <summary>Read and write through an instance field.</summary>
            internal static LateBoundMemberSpec Field(string memberName, string fieldName, Type? expected)
            {
                return new LateBoundMemberSpec(memberName, null, fieldName, null, fieldName, expected);
            }

            /// <summary>
            /// Capture through a public property getter, restore through the
            /// backing field — the asymmetric pattern most native
            /// <c>Read()</c> implementations use.
            /// </summary>
            internal static LateBoundMemberSpec PropToField(
                string memberName, string propName, string fieldName, Type? expected)
            {
                return new LateBoundMemberSpec(memberName, propName, null, null, fieldName, expected);
            }
        }

        /// <summary>
        /// Builds a late-bound member contract from capture/restore specs.
        /// Every spec must resolve — a single missing or mistyped member
        /// aborts the whole contract rather than registering a partial or
        /// guessed surface. <paramref name="postWriteHooks"/> names
        /// parameterless instance methods the native <c>Read()</c> invokes to
        /// resync menus/messages; each resolved hook runs guarded after every
        /// member write (the hooks are idempotent resync methods, so running
        /// them per member is safe and keeps them firing even when a partial
        /// payload restores only some members). Internal for tests.
        /// </summary>
        /// <param name="resolved">The component type carrying the members.</param>
        /// <param name="specs">The ordered member specs.</param>
        /// <param name="postWriteHooks">Optional resync method names.</param>
        internal static IReadOnlyList<GenericStateMember>? BuildLateBoundMembers(
            Type resolved,
            IReadOnlyList<LateBoundMemberSpec> specs,
            params string[] postWriteHooks)
        {
            if (specs == null || specs.Count == 0)
            {
                return null;
            }

            var hooks = new List<MethodInfo>(postWriteHooks?.Length ?? 0);
            if (postWriteHooks != null)
            {
                foreach (var hookName in postWriteHooks)
                {
                    var hook = FindInheritedMethod(resolved, hookName);
                    if (hook != null)
                    {
                        hooks.Add(hook);
                    }
                }
            }

            var members = new List<GenericStateMember>(specs.Count);
            foreach (var spec in specs)
            {
                Func<IGH_DocumentObject, object?>? read = null;
                Action<IGH_DocumentObject, object?>? write = null;
                Type? memberType = null;

                if (spec.CaptureProp != null)
                {
                    var prop = resolved.GetProperty(
                        spec.CaptureProp,
                        BindingFlags.Public | BindingFlags.Instance);
                    if (prop == null || !prop.CanRead)
                    {
                        return null;
                    }

                    memberType = prop.PropertyType;
                    read = obj => prop.GetValue(obj);
                }
                else if (spec.CaptureField != null)
                {
                    var field = FindInstanceField(resolved, spec.CaptureField);
                    if (field == null)
                    {
                        return null;
                    }

                    memberType = field.FieldType;
                    read = obj => field.GetValue(obj);
                }

                if (spec.RestoreProp != null)
                {
                    var prop = resolved.GetProperty(
                        spec.RestoreProp,
                        BindingFlags.Public | BindingFlags.Instance);
                    if (prop == null || prop.GetSetMethod() == null ||
                        (memberType != null && prop.PropertyType != memberType))
                    {
                        return null;
                    }

                    memberType ??= prop.PropertyType;
                    write = (obj, value) => prop.SetValue(obj, value);
                }
                else if (spec.RestoreField != null)
                {
                    var field = FindInstanceField(resolved, spec.RestoreField);
                    if (field == null || field.IsInitOnly ||
                        (memberType != null && field.FieldType != memberType))
                    {
                        return null;
                    }

                    memberType ??= field.FieldType;
                    write = (obj, value) => field.SetValue(obj, value);
                }

                if (read == null || write == null || memberType == null)
                {
                    return null;
                }

                if (spec.Expected != null ? memberType != spec.Expected : !memberType.IsEnum)
                {
                    return null;
                }

                var innerWrite = write;
                var hookList = hooks;
                members.Add(new GenericStateMember(
                    spec.MemberName,
                    memberType,
                    read,
                    (obj, value) =>
                    {
                        innerWrite(obj, value);
                        TryInvokeHooks(hookList, obj);
                    }));
            }

            return members;
        }

        /// <summary>
        /// Builds the Weaverbird dynamic-preview contract
        /// (<c>WeaverbirdBeakCommon.ISubDBaseComponent</c>, abstract base of the
        /// SubD/Smoothing family in Weaverbird.Gh.CommonSdk.gha). The native
        /// <c>Write()</c> persists a <c>DynamicPreview</c> item from a private
        /// field of the nested enum type <c>DynamicPreviewMethods</c> — the
        /// component's context-menu "calculation level" restraint
        /// (<c>Unset</c>/<c>BlockAndCancel</c>/<c>ContinueAnyways</c>/
        /// <c>LowerDown</c>). The member is detected by shape — a private
        /// instance field whose nested enum type is named
        /// <c>DynamicPreviewMethods</c> — so the contract survives field
        /// renaming; the enum value travels as its member name through the
        /// shared codec. Returns <see langword="null"/> when the shape is
        /// absent — never a partial contract. Internal for tests, which
        /// exercise the delegates on a stand-in type.
        /// </summary>
        /// <param name="resolved">The component type carrying the field.</param>
        internal static IReadOnlyList<GenericStateMember>? BuildWeaverbirdDynamicPreviewMembers(Type resolved)
        {
            var field = resolved
                .GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
                .FirstOrDefault(f => f.FieldType.IsEnum && f.FieldType.Name == "DynamicPreviewMethods");
            if (field == null || field.IsInitOnly)
            {
                return null;
            }

            return new[]
            {
                new GenericStateMember(
                    "DynamicPreview",
                    field.FieldType,
                    obj => field.GetValue(obj),
                    (obj, value) => field.SetValue(obj, value)),
            };
        }

        /// <summary>
        /// Builds the LunchBox reader/writer data-structure contract
        /// (<c>LunchBox.CSVCreate</c>, <c>CSVRead</c>, <c>ExcelReadNew</c>,
        /// <c>ExcelWriteNew</c>, <c>TextReader</c>). The native archive stores
        /// a single <c>DataStruct</c> boolean; the native <c>Read()</c> then
        /// mirrors it into a derived boolean (<c>_asColumns</c>/<c>_asBlob</c>)
        /// and the display string (<c>_dataStruct</c>) before running
        /// <c>AssignMessage</c> — the contract reproduces that mirror exactly.
        /// Internal for tests.
        /// </summary>
        internal static IReadOnlyList<GenericStateMember>? BuildLunchBoxDataStructMembers(
            Type resolved,
            string persistedFieldName,
            string mirrorBoolFieldName,
            string mirrorStringFieldName,
            string trueText,
            string falseText)
        {
            var persisted = FindInstanceField(resolved, persistedFieldName);
            var mirrorBool = FindInstanceField(resolved, mirrorBoolFieldName);
            var mirrorString = FindInstanceField(resolved, mirrorStringFieldName);
            if (persisted == null || persisted.FieldType != typeof(bool) ||
                mirrorBool == null || mirrorBool.FieldType != typeof(bool) ||
                mirrorString == null || mirrorString.FieldType != typeof(string))
            {
                return null;
            }

            var hooks = new List<MethodInfo>();
            var assignMessage = FindInheritedMethod(resolved, "AssignMessage");
            if (assignMessage != null)
            {
                hooks.Add(assignMessage);
            }

            return new[]
            {
                new GenericStateMember(
                    "DataStruct",
                    typeof(bool),
                    obj => persisted.GetValue(obj),
                    (obj, value) =>
                    {
                        var flag = (bool)value!;
                        persisted.SetValue(obj, flag);
                        mirrorBool.SetValue(obj, !flag);
                        mirrorString.SetValue(obj, flag ? trueText : falseText);
                        TryInvokeHooks(hooks, obj);
                    }),
            };
        }

        /// <summary>
        /// Registers a late-bound contract built through
        /// <see cref="BuildLateBoundMembers"/>; a no-op when the type is not
        /// loaded or the surface does not match — never partial.
        /// </summary>
        private static void RegisterLateBoundContract(
            string fullTypeName,
            LateBoundMemberSpec[] specs,
            params string[] postWriteHooks)
        {
            try
            {
                var resolved = ResolveLateBoundType(fullTypeName);
                var members = resolved == null
                    ? null
                    : BuildLateBoundMembers(resolved, specs, postWriteHooks);
                if (resolved != null && members != null)
                {
                    RegisterCore(resolved, members);
                }
            }
            catch
            {
                // Late-bound registration must never break object handling.
            }
        }

        /// <summary>
        /// Registers a contract built by a bespoke member builder against a
        /// resolved late-bound type; a no-op when the type is absent or the
        /// builder rejects the surface.
        /// </summary>
        private static void RegisterLateBoundContract(
            string fullTypeName,
            Func<Type, IReadOnlyList<GenericStateMember>?> builder)
        {
            try
            {
                var resolved = ResolveLateBoundType(fullTypeName);
                var members = resolved == null ? null : builder(resolved);
                if (resolved != null && members != null)
                {
                    RegisterCore(resolved, members);
                }
            }
            catch
            {
                // Late-bound registration must never break object handling.
            }
        }

        /// <summary>
        /// The Human (human.gha) late-bound contracts — verified against the
        /// installed plugin's native <c>Write()</c>/<c>Read()</c> bodies.
        /// </summary>
        private static void RegisterHumanContracts()
        {
            // Bake components: two booleans; the previously-baked GUID lists
            // are Rhino-document references — session-local, never captured.
            var bakeSpec = new[]
            {
                LateBoundMemberSpec.Field("DeleteOldBakes", "DeleteOldBakes", typeof(bool)),
                LateBoundMemberSpec.Field("PreserveTrees", "PreserveTrees", typeof(bool)),
            };
            RegisterLateBoundContract("Human.BakeGeometry", bakeSpec, "UpdateMessage");
            RegisterLateBoundContract("Human.BakeGeometry_DEPRECATED", bakeSpec, "UpdateMessage");

            // The pipeline persists the same eight filter items as the
            // native Geometry Pipeline plus the attribute-change listener
            // flag; native Read restores most through the backing fields.
            RegisterLateBoundContract(
                "Human.DynamicPipeline",
                new[]
                {
                    LateBoundMemberSpec.PropToField("LayerFilter", "LayerFilter", "m_layerFilter", typeof(string)),
                    LateBoundMemberSpec.PropToField("NameFilter", "NameFilter", "m_nameFilter", typeof(string)),
                    LateBoundMemberSpec.Prop("TypeFilter", "TypeFilter", typeof(ObjectType)),
                    LateBoundMemberSpec.PropToField("IncludeLocked", "IncludeLocked", "m_includeLocked", typeof(bool)),
                    LateBoundMemberSpec.PropToField("IncludeHidden", "IncludeHidden", "m_includeHidden", typeof(bool)),
                    LateBoundMemberSpec.PropToField("GroupByLayer", "GroupByLayer", "m_groupLayer", typeof(bool)),
                    LateBoundMemberSpec.PropToField("GroupByType", "GroupByType", "m_groupType", typeof(bool)),
                    LateBoundMemberSpec.PropToField("enableFullPath", "enableFullPath", "m_enableFullPath", typeof(bool)),
                    LateBoundMemberSpec.Field("listenToAttributes", "m_listenToAttributeChanges", typeof(bool)),
                },
                "UpdateMenu");

            RegisterLateBoundContract(
                "Human.FilterByItem",
                new[] { LateBoundMemberSpec.Field("invert", "invert", typeof(bool)) },
                "UpdateMessage");
            RegisterLateBoundContract(
                "Human.SelectedObjects",
                new[] { LateBoundMemberSpec.Field("LiveMode", "liveMode", typeof(bool)) },
                "UpdateMessage");

            var viewportSpec = new[]
            {
                LateBoundMemberSpec.Field("AnimateRestore", "animateRestore", typeof(bool)),
                LateBoundMemberSpec.Field("RestoreFrames", "restoreFrames", typeof(int)),
            };
            RegisterLateBoundContract("Human.ModifyViewport", viewportSpec, "updateMessage");
            RegisterLateBoundContract("Human.ModifyViewport_DEPRECATED", viewportSpec, "updateMessage");

            // The to-screen family: the scale-with-viewport flag plus the
            // viewport filter (captured via property, restored via field).
            var toScreenSpec = new[]
            {
                LateBoundMemberSpec.Field("m_scWithvp", "m_scWithvp", typeof(bool)),
                LateBoundMemberSpec.PropToField("viewportFilter", "ViewportFilter", "_ViewportFilter", typeof(string)),
            };
            RegisterLateBoundContract("Human.CurveToScreen", toScreenSpec, "UpdateMenu");
            RegisterLateBoundContract("Human.MeshToScreen", toScreenSpec, "UpdateMenu");
            RegisterLateBoundContract("Human.MeshToScreen_ALSO_DEPRECATED", toScreenSpec, "UpdateMenu");
            RegisterLateBoundContract("Human.PointToScreen", toScreenSpec, "UpdateMenu");
            RegisterLateBoundContract("Human.TextToScreen", toScreenSpec, "UpdateMenu");

            // ScreenToWorldTag adds the two plugin-enum members.
            RegisterLateBoundContract(
                "Human.ScreenToWorldTag",
                new[]
                {
                    LateBoundMemberSpec.Field("scaleWithViewport", "_scaleWithViewport", typeof(bool)),
                    LateBoundMemberSpec.PropToField("viewportFilter", "ViewportFilter", "_viewportFilter", typeof(string)),
                    LateBoundMemberSpec.Field("endGlyph", "_endGlyph", null),
                    LateBoundMemberSpec.Field("drawMode", "_drawMode", null),
                },
                "UpdateMenu");

            // The viewport-filter-only family.
            var filterOnlySpec = new[]
            {
                LateBoundMemberSpec.PropToField("viewportFilter", "ViewportFilter", "_ViewportFilter", typeof(string)),
            };
            RegisterLateBoundContract("Human.ScreenOrientedMesh", filterOnlySpec, "UpdateMenu");
            RegisterLateBoundContract("Human.ScreenOrientedMesh_Deprecated", filterOnlySpec, "UpdateMenu");
            RegisterLateBoundContract("Human.ScreenOrientedText", filterOnlySpec, "UpdateMenu");
            RegisterLateBoundContract("Human.CustomPreviewLineWeights", filterOnlySpec, "UpdateMenu");
            RegisterLateBoundContract("Human.CustomPreviewMaterials", filterOnlySpec, "UpdateMenu");
            RegisterLateBoundContract("Human.Deprecated.CustomPreviewLineWeights", filterOnlySpec, "UpdateMenu");

            var explodeSpec = new[]
            {
                LateBoundMemberSpec.PropToField("explodeGeom", "explodeGeom", "m_explodeGeom", typeof(bool)),
            };
            RegisterLateBoundContract("Human.BlockExplode", explodeSpec, "UpdateMenu");
            RegisterLateBoundContract("Human.BlockExplode_DEPRECATED", explodeSpec, "UpdateMenu");

            var fullPathSpec = new[]
            {
                LateBoundMemberSpec.PropToField("enableFullPath", "enableFullPath", "m_enableFullPath", typeof(bool)),
            };
            RegisterLateBoundContract("Human.CreateAttributes", fullPathSpec, "UpdateMenu");
            RegisterLateBoundContract("Human.CreateAttributes_DEPRECATED", fullPathSpec, "UpdateMenu");
            RegisterLateBoundContract("Human.CreateAttributes_also_deprecated", fullPathSpec, "UpdateMenu");
            RegisterLateBoundContract("Human.CreateModifyLayers", fullPathSpec, "UpdateMenu");
            RegisterLateBoundContract("Human.DeleteOnLayer", fullPathSpec, "UpdateMenu");
        }

        /// <summary>
        /// The HumanUI (HumanUI.gha) late-bound contracts — verified against
        /// the installed plugin. Enum fields serialize as names through the
        /// shared member codec; the resync hook reproduces the native
        /// <c>Read()</c> menu/message update. <c>AddEventsEnabled</c> is
        /// persisted natively under the placeholder name
        /// <c>SomeProperty</c> — the member name uses the informative field
        /// name instead.
        /// </summary>
        private static void RegisterHumanUiContracts()
        {
            RegisterLateBoundContract(
                "HumanUI.Components.UI_Elements.CreateButton_Component",
                new[] { LateBoundMemberSpec.Field("ButtonStyle", "bs", null) },
                "UpdateMenu");
            RegisterLateBoundContract(
                "HumanUI.Components.UI_Elements.CreateMultiShape_Component",
                new[] { LateBoundMemberSpec.Field("ClickMode", "clickMode", null) },
                "UpdateMessage");
            RegisterLateBoundContract(
                "HumanUI.Components.UI_Elements.CreatePullDown_Component",
                new[] { LateBoundMemberSpec.Field("showLabel", "showLabel", typeof(bool)) });
            RegisterLateBoundContract(
                "HumanUI.Components.UI_Elements.CreateSlider_Component",
                new[]
                {
                    LateBoundMemberSpec.Field("ShowTicks", "showTicks", typeof(bool)),
                    LateBoundMemberSpec.Field("ShowTooltip", "showTooltip", typeof(bool)),
                    LateBoundMemberSpec.Field("ShowValLabel", "showValueReadout", typeof(bool)),
                    LateBoundMemberSpec.Field("ShowBounds", "showBounds", typeof(bool)),
                    LateBoundMemberSpec.Field("showLabel", "showLabel", typeof(bool)),
                });
            RegisterLateBoundContract(
                "HumanUI.Components.UI_Elements.CreateTextBox_Component",
                new[] { LateBoundMemberSpec.Field("showLabel", "showLabel", typeof(bool)) });
            RegisterLateBoundContract(
                "HumanUI.Components.UI_Main.AddElements_Component",
                new[] { LateBoundMemberSpec.Field("DoVLChecking", "DoVLChecking", typeof(bool)) },
                "updateMessage");

            // Covers the derived CreateTransparentWindow_Component via the
            // base-type member walk.
            RegisterLateBoundContract(
                "HumanUI.Components.UI_Main.LaunchWindow_Component",
                new[]
                {
                    LateBoundMemberSpec.Field("ChildStatus", "winChildStatus", null),
                    LateBoundMemberSpec.Field("EnableHorizScroll", "enableHorizScroll", typeof(bool)),
                },
                "UpdateMenu");
            RegisterLateBoundContract(
                "HumanUI.LaunchWindow_Component_DEPRECATED",
                new[] { LateBoundMemberSpec.Field("MakeChild", "makeChild", typeof(bool)) },
                "UpdateMenu");

            var listenerSpec = new[]
            {
                LateBoundMemberSpec.Field("AddEventsEnabled", "AddEventsEnabled", typeof(bool)),
            };
            RegisterLateBoundContract("HumanUI.ValueListener_Component", listenerSpec, "updateMessage");
            RegisterLateBoundContract("HumanUI.ValueListener_Component_DEPRECATED", listenerSpec, "updateMessage");
        }

        /// <summary>
        /// The LunchBox (LunchBox.gha) late-bound contracts — one persisted
        /// mode member per component. String mode fields replay the private
        /// <c>Enable*</c>/<c>AssignMessage</c> recomputation hooks the native
        /// <c>Read()</c> runs so the mirrored booleans and message text
        /// resync; the reader family mirrors its <c>DataStruct</c> flag into
        /// the derived fields through
        /// <see cref="BuildLunchBoxDataStructMembers"/>.
        /// </summary>
        private static void RegisterLunchBoxContracts()
        {
            var encryptSpec = new[]
            {
                LateBoundMemberSpec.Field("Encryption", "_encrypt", typeof(string)),
            };
            RegisterLateBoundContract("LunchBox.CreateGeometryHash", encryptSpec, "EnableEncryption", "AssignMessage");
            RegisterLateBoundContract("LunchBox.Nodes.Utility.EncryptString", encryptSpec, "EnableEncryption", "AssignMessage");
            RegisterLateBoundContract("LunchBox.Nodes.Utility.DecryptString", encryptSpec, "EnableEncryption", "AssignMessage");

            // The serializer pair persists its mode under the same
            // 'Encryption' archive name.
            var serializerSpec = new[]
            {
                LateBoundMemberSpec.Field("Encryption", "_serializer", typeof(string)),
            };
            RegisterLateBoundContract("LunchBox.Serialize", serializerSpec, "EnableSerializer", "AssignMessage");
            RegisterLateBoundContract("LunchBox.Nodes.Utility.Deserialize", serializerSpec, "EnableSerializer", "AssignMessage");

            RegisterLateBoundContract(
                "LunchBox.CreateGuid",
                new[] { LateBoundMemberSpec.Field("Format", "_format", typeof(string)) },
                "EnableEncryption",
                "AssignMessage");

            RegisterLateBoundContract(
                "LunchBox.CSVCreate",
                type => BuildLunchBoxDataStructMembers(
                    type, "_asRows", "_asColumns", "_dataStruct", "Input Rows", "Input Columns"));
            RegisterLateBoundContract(
                "LunchBox.ExcelWriteNew",
                type => BuildLunchBoxDataStructMembers(
                    type, "_asRows", "_asColumns", "_dataStruct", "Input Rows", "Input Columns"));
            RegisterLateBoundContract(
                "LunchBox.CSVRead",
                type => BuildLunchBoxDataStructMembers(
                    type, "_asRows", "_asColumns", "_dataStruct", "Output Rows", "Output Columns"));
            RegisterLateBoundContract(
                "LunchBox.ExcelReadNew",
                type => BuildLunchBoxDataStructMembers(
                    type, "_asRows", "_asColumns", "_dataStruct", "Output Rows", "Output Columns"));
            RegisterLateBoundContract(
                "LunchBox.TextReader",
                type => BuildLunchBoxDataStructMembers(
                    type, "_asLines", "_asBlob", "_dataStruct", "Read Lines", "Read Blob"));
        }

        /// <summary>
        /// The LunchBoxML (LunchBoxML.gha) late-bound contracts — the
        /// normalize node's persisted fields, the column-name list whose
        /// restore rebuilds the component's outputs through
        /// <c>UpdateParamNames</c>, and the three enum mode params. The
        /// public menu-mirror fields (<c>NormalizeModeInt</c>,
        /// <c>Refresh</c>, etc.) are not persisted natively and stay out.
        /// </summary>
        private static void RegisterLunchBoxMlContracts()
        {
            RegisterLateBoundContract(
                "ProvingGround.MachineLearning.MLnodeNormalize",
                new[]
                {
                    LateBoundMemberSpec.Field("m_useCDF", "useCDF", typeof(bool)),
                    LateBoundMemberSpec.Field("m_maxBins", "maxBins", typeof(int)),
                });
            RegisterLateBoundContract(
                "ProvingGround.MachineLearning.MLnodeGetColumnNames",
                new[] { LateBoundMemberSpec.Field("columns", "columnNames", typeof(string[])) },
                "UpdateParamNames");
            RegisterLateBoundContract(
                "ProvingGround.MachineLearning.NormalizeMode_Param",
                new[] { LateBoundMemberSpec.Prop("m_normalizeMode", "NormalizeMode", null) });
            RegisterLateBoundContract(
                "ProvingGround.MachineLearning.ReplacementMode_Param",
                new[] { LateBoundMemberSpec.Prop("m_replacementMode", "ReplacementMode", null) });
            RegisterLateBoundContract(
                "ProvingGround.MachineLearning.SVMKernelType_Param",
                new[] { LateBoundMemberSpec.Prop("m_SVMKernelType", "KernelType", null) });
        }

        /// <summary>
        /// Finds an instance field anywhere in the base-type chain —
        /// <see cref="Type.GetField(string, BindingFlags)"/> does not surface
        /// private fields declared on base types.
        /// </summary>
        private static FieldInfo? FindInstanceField(Type type, string name)
        {
            for (var current = type; current != null; current = current.BaseType)
            {
                var field = current.GetField(
                    name,
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
                if (field != null)
                {
                    return field;
                }
            }

            return null;
        }

        /// <summary>
        /// Finds a parameterless void instance method anywhere in the
        /// base-type chain — used for the resync hooks
        /// (<c>UpdateMenu</c>/<c>updateMessage</c>/…) the native
        /// <c>Read()</c> invokes.
        /// </summary>
        private static MethodInfo? FindInheritedMethod(Type type, string name)
        {
            for (var current = type; current != null; current = current.BaseType)
            {
                var method = current.GetMethod(
                    name,
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
                if (method != null && method.GetParameters().Length == 0 && method.ReturnType == typeof(void))
                {
                    return method;
                }
            }

            return null;
        }

        /// <summary>
        /// Invokes each resolved resync hook guarded — a hook that throws
        /// (missing attributes, no document) never fails the member write,
        /// matching how the plugin's next solve resyncs anyway.
        /// </summary>
        private static void TryInvokeHooks(IReadOnlyList<MethodInfo> hooks, IGH_DocumentObject obj)
        {
            foreach (var hook in hooks)
            {
                try
                {
                    hook.Invoke(obj, null);
                }
                catch
                {
                    // Resync hooks are cosmetic until the next solve/redraw.
                }
            }
        }

        /// <summary>
        /// The verified multi-dimensional slider contract, in capture/restore order.
        /// </summary>
        private static IReadOnlyList<GenericStateMember> BuiltInSliderMembers()
        {
            return new[]
            {
                GenericStateMember.Member<GH_MultiDimensionalSlider, GH_MDSliderMode>(
                    "SliderMode",
                    slider => slider.SliderMode,
                    (slider, value) => slider.SliderMode = value),
                GenericStateMember.Member<GH_MultiDimensionalSlider, Interval>(
                    "XInterval",
                    slider => slider.XInterval,
                    (slider, value) => slider.XInterval = value),
                GenericStateMember.Member<GH_MultiDimensionalSlider, Interval>(
                    "YInterval",
                    slider => slider.YInterval,
                    (slider, value) => slider.YInterval = value),
                GenericStateMember.Member<GH_MultiDimensionalSlider, Interval>(
                    "ZInterval",
                    slider => slider.ZInterval,
                    (slider, value) => slider.ZInterval = value),
                GenericStateMember.Member<GH_MultiDimensionalSlider, Point3d>(
                    "Value",
                    slider => slider.Value,
                    (slider, value) => slider.Value = value),
            };
        }

        /// <summary>
        /// The verified control knob (<see cref="GH_DialKnob"/>) contract,
        /// matching the native <c>DialData</c> archive items. Constraints are
        /// restored before the current value so the setter range applies.
        /// </summary>
        private static IReadOnlyList<GenericStateMember> BuiltInDialKnobMembers()
        {
            return new[]
            {
                GenericStateMember.Member<GH_DialKnob, decimal>(
                    "Minimum",
                    knob => knob.Minimum,
                    (knob, value) => knob.Minimum = value),
                GenericStateMember.Member<GH_DialKnob, decimal>(
                    "Maximum",
                    knob => knob.Maximum,
                    (knob, value) => knob.Maximum = value),
                GenericStateMember.Member<GH_DialKnob, decimal>(
                    "Range",
                    knob => knob.Range,
                    (knob, value) => knob.Range = value),
                GenericStateMember.Member<GH_DialKnob, int>(
                    "Decimals",
                    knob => knob.Decimals,
                    (knob, value) => knob.Decimals = value),
                GenericStateMember.Member<GH_DialKnob, bool>(
                    "Limit",
                    knob => knob.Limit,
                    (knob, value) => knob.Limit = value),
                GenericStateMember.Member<GH_DialKnob, decimal>(
                    "Value",
                    knob => knob.Value,
                    (knob, value) => knob.Value = value),
            };
        }

        /// <summary>
        /// The verified digit scroller contract, matching the native
        /// <c>Scroller</c> archive items (Digits, Prefix, Radix, Suffix, Value)
        /// exposed through the read-only <see cref="GH_DigitScroller.Scroller"/>
        /// surface. The value additionally mirrors the private
        /// <c>m_currentValue</c> field that carries the emitted number.
        /// </summary>
        private static IReadOnlyList<GenericStateMember> BuiltInDigitScrollerMembers()
        {
            return new[]
            {
                GenericStateMember.Member<GH_DigitScroller, int>(
                    "Digits",
                    scroller => scroller.Scroller.Digits,
                    (scroller, value) => scroller.Scroller.Digits = value),
                GenericStateMember.Member<GH_DigitScroller, int>(
                    "Radix",
                    scroller => scroller.Scroller.Radix,
                    (scroller, value) => scroller.Scroller.Radix = value),
                GenericStateMember.Member<GH_DigitScroller, string>(
                    "Prefix",
                    scroller => scroller.Scroller.Prefix,
                    (scroller, value) => scroller.Scroller.Prefix = value),
                GenericStateMember.Member<GH_DigitScroller, string>(
                    "Suffix",
                    scroller => scroller.Scroller.Suffix,
                    (scroller, value) => scroller.Scroller.Suffix = value),
                GenericStateMember.Member<GH_DigitScroller, decimal>(
                    "Value",
                    scroller => CaptureDigitScrollerRaw(scroller),
                    (scroller, value) => RestoreDigitScrollerValue(scroller, value)),
            };
        }

        /// <summary>
        /// Captures the digit scroller's <c>Value</c> member as the raw digit
        /// buffer (<c>display * 10^DecimalPlaces</c>) without touching the
        /// culture-sensitive <c>GH_DigitNumber.Value</c>/<c>Scroller.Value</c>
        /// getters: the cells in <c>PrimaryDigits</c> joined in order are the
        /// buffer, and <c>PrimaryPositive</c> carries the sign. Falls back to
        /// the native getter if the reflection surface is unavailable.
        /// </summary>
        private static decimal CaptureDigitScrollerRaw(GH_DigitScroller scroller)
        {
            var number = DigitScrollerNumberField?.GetValue(scroller.Scroller);
            if (DigitScrollerPrimaryDigitsProperty?.GetValue(number) is IList digits && digits.Count > 0)
            {
                decimal raw = 0m;
                foreach (var digit in digits)
                {
                    raw = (raw * 10m) + Convert.ToInt32(digit, CultureInfo.InvariantCulture);
                }

                return DigitScrollerPrimaryPositiveProperty?.GetValue(number) as bool? == false ? -raw : raw;
            }

            return scroller.Scroller.Value;
        }

        /// <summary>
        /// Restores the digit scroller's <c>Value</c> member: the captured
        /// integer is the raw digit buffer (<c>display * 10^DecimalPlaces</c>),
        /// which is also what the component emits. Writing it back through the
        /// <c>GH_DigitNumber</c> display-symmetric setter
        /// (<c>raw / 10^DecimalPlaces</c>) restores the original digit cells
        /// — and therefore the original raw value — idempotently, unlike the
        /// native <c>Read</c> which feeds the raw buffer through the
        /// display-interpreting <c>Scroller.Value</c> setter. The private
        /// <c>m_currentValue</c> sink then receives the post-restore raw value
        /// exactly as the native read path does.
        /// </summary>
        private static void RestoreDigitScrollerValue(GH_DigitScroller scroller, decimal raw)
        {
            var number = DigitScrollerNumberField?.GetValue(scroller.Scroller);
            var numberValue = number?.GetType().GetProperty("Value");
            if (number != null && numberValue != null && numberValue.CanWrite)
            {
                decimal scale = 1m;
                for (var i = 0; i < scroller.Scroller.DecimalPlaces; i++)
                {
                    scale *= 10m;
                }

                // The VB-compiled setter formats the display value through a
                // picture format resolved against CurrentCulture; pinning the
                // invariant culture keeps the digit-cell mapping positional
                // under every locale.
                var culture = Thread.CurrentThread.CurrentCulture;
                var uiCulture = Thread.CurrentThread.CurrentUICulture;
                try
                {
                    Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
                    Thread.CurrentThread.CurrentUICulture = CultureInfo.InvariantCulture;
                    numberValue.SetValue(number, raw / scale);
                }
                finally
                {
                    Thread.CurrentThread.CurrentCulture = culture;
                    Thread.CurrentThread.CurrentUICulture = uiCulture;
                }
            }
            else
            {
                // Fallback mirrors the native Read path verbatim.
                scroller.Scroller.Value = raw;
            }

            // m_currentValue carries the emitted raw buffer; reading it back
            // through the culture-sensitive Scroller.Value getter would
            // miswrite the display value under locales like en-US.
            DigitScrollerCurrentValueField?.SetValue(scroller, raw);
        }

        /// <summary>
        /// The verified geometry pipeline contract: the document filters that
        /// decide which Rhino objects are pulled. Referenced geometry itself is
        /// never captured — only the filter configuration.
        /// </summary>
        private static IReadOnlyList<GenericStateMember> BuiltInGeometryPipelineMembers()
        {
            return new[]
            {
                GenericStateMember.Member<GH_GeometryPipeline, string>(
                    "LayerFilter",
                    pipeline => pipeline.LayerFilter,
                    (pipeline, value) => pipeline.LayerFilter = value),
                GenericStateMember.Member<GH_GeometryPipeline, string>(
                    "NameFilter",
                    pipeline => pipeline.NameFilter,
                    (pipeline, value) => pipeline.NameFilter = value),
                GenericStateMember.Member<GH_GeometryPipeline, ObjectType>(
                    "TypeFilter",
                    pipeline => pipeline.TypeFilter,
                    (pipeline, value) => pipeline.TypeFilter = value),
                GenericStateMember.Member<GH_GeometryPipeline, bool>(
                    "IncludeLocked",
                    pipeline => pipeline.IncludeLocked,
                    (pipeline, value) => pipeline.IncludeLocked = value),
                GenericStateMember.Member<GH_GeometryPipeline, bool>(
                    "IncludeHidden",
                    pipeline => pipeline.IncludeHidden,
                    (pipeline, value) => pipeline.IncludeHidden = value),
                GenericStateMember.Member<GH_GeometryPipeline, bool>(
                    "GroupByLayer",
                    pipeline => pipeline.GroupByLayer,
                    (pipeline, value) => pipeline.GroupByLayer = value),
                GenericStateMember.Member<GH_GeometryPipeline, bool>(
                    "GroupByType",
                    pipeline => pipeline.GroupByType,
                    (pipeline, value) => pipeline.GroupByType = value),
            };
        }

        /// <summary>
        /// The verified trigger (<see cref="GH_Timer"/>) contract.
        /// <c>Interval</c> is the signed effective period in milliseconds —
        /// values at or below zero mean manual triggering. The remembered
        /// <c>TimerInterval</c> period and the locked target list are not
        /// publicly writable and are therefore outside the contract.
        /// </summary>
        private static IReadOnlyList<GenericStateMember> BuiltInTimerMembers()
        {
            return new[]
            {
                GenericStateMember.Member<GH_Timer, int>(
                    "Interval",
                    timer => timer.Interval,
                    (timer, value) => timer.Interval = value),
                GenericStateMember.Member<GH_Timer, bool>(
                    "LockTargets",
                    timer => timer.LockTargets,
                    (timer, value) => timer.LockTargets = value),
            };
        }

        /// <summary>
        /// The verified image sampler (<see cref="GH_ImageSampler"/>) contract,
        /// matching the members its native <c>Write()</c> persists —
        /// <c>FilePath</c>, <c>SaveInFile</c>, <c>AutoUpdate</c>,
        /// <c>Interpolate</c>, <c>Umin</c>/<c>Umax</c>/<c>Vmin</c>/<c>Vmax</c>,
        /// <c>Wrap</c> and <c>Filter</c> — in native archive order.
        /// <c>ImageFilePath</c> restores through the same
        /// <c>set_ImageFilePath</c> sink the native <c>Read()</c> uses, behind
        /// its <see cref="File.Exists"/> guard: a non-existent path raises a
        /// <see cref="FileNotFoundException"/> so the member surfaces as a
        /// <c>generic-state.write-failed</c> diagnostic instead of silently
        /// dropping the reference. <c>ImageAutoUpdate</c> restores through the
        /// private <c>m_autoUpdate</c> field — the native <c>Read()</c> sink —
        /// so no file watcher (<c>rhcommon_c</c>) is engaged. The embedded
        /// <c>LocalImage</c> bitmap is a re-suppliable payload and the derived
        /// <c>ImageBitsLocked</c> flag has no writable member; both are
        /// intentionally outside the contract.
        /// </summary>
        private static IReadOnlyList<GenericStateMember> BuiltInImageSamplerMembers()
        {
            return new[]
            {
                GenericStateMember.Member<GH_ImageSampler, string>(
                    "ImageFilePath",
                    sampler => sampler.ImageFilePath,
                    RestoreImageSamplerFilePath),
                GenericStateMember.Member<GH_ImageSampler, bool>(
                    "ImageSaveInFile",
                    sampler => sampler.ImageSaveInFile,
                    (sampler, value) => sampler.ImageSaveInFile = value),
                GenericStateMember.Member<GH_ImageSampler, bool>(
                    "ImageAutoUpdate",
                    sampler => sampler.ImageAutoUpdate,
                    (sampler, value) => ImageSamplerAutoUpdateField?.SetValue(sampler, value)),
                GenericStateMember.Member<GH_ImageSampler, bool>(
                    "SamplerInterpolate",
                    sampler => sampler.SamplerInterpolate,
                    (sampler, value) => sampler.SamplerInterpolate = value),
                GenericStateMember.Member<GH_ImageSampler, UVInterval>(
                    "SamplerDomain",
                    sampler => sampler.SamplerDomain,
                    (sampler, value) => sampler.SamplerDomain = value),
                GenericStateMember.Member<GH_ImageSampler, WrapMode>(
                    "SamplerWrapMode",
                    sampler => sampler.SamplerWrapMode,
                    (sampler, value) => sampler.SamplerWrapMode = value),
                GenericStateMember.Member<GH_ImageSampler, GH_SamplingFilter>(
                    "SamplerFilter",
                    sampler => sampler.SamplerFilter,
                    (sampler, value) => sampler.SamplerFilter = value),
            };
        }

        /// <summary>
        /// Restores the image sampler's <c>ImageFilePath</c> member through the
        /// public setter — the same sink the native <c>Read()</c> calls — under
        /// the same <see cref="File.Exists"/> guard: a non-empty path that does
        /// not resolve throws so the failure surfaces as a diagnostic rather
        /// than a silently empty sampler. An empty path clears the member
        /// (the setter skips watcher creation on whitespace input, so clearing
        /// stays host-independent).
        /// </summary>
        private static void RestoreImageSamplerFilePath(GH_ImageSampler sampler, string path)
        {
            if (!string.IsNullOrWhiteSpace(path) && !File.Exists(path))
            {
                throw new FileNotFoundException(
                    $"The image file '{path}' does not exist on this machine; re-reference it manually.",
                    path);
            }

            sampler.ImageFilePath = path;
        }
    }
}

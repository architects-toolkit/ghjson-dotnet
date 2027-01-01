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
using System.Collections.Generic;
using System.Linq;
using GhJSON.Core;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Serialization;
using GhJSON.Grasshopper.Serialization.ObjectHandlers;
using GH_IO.Serialization;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Grasshopper.Kernel.Special;
using Newtonsoft.Json.Linq;
using Xunit;

namespace GhJSON.Grasshopper.Tests.Serialization
{
    /// <summary>
    /// Verifies the third-party plugin handlers — MetaHopper select-button
    /// components (<c>metahopper.selection</c>) and Urbano (<c>urbano.state</c>) — on
    /// stand-in types that mirror the verified reflection/archive surfaces of
    /// <c>metahopper_0.gha</c>/<c>Urbano.gha</c>, which are not compile-time
    /// references. Also covers the late-bound <c>MetaHopper.GroupToggler</c>
    /// generic-state contract. Uses standalone SDK objects only — no Rhino
    /// runtime activation.
    /// </summary>
    public class ThirdPartyPluginHandlerTests
    {
        // ─────────────────────────── Metahopper ───────────────────────────

        /// <summary>
        /// Stand-in for <c>MetaHopper.MH_SelectButtonComponent</c>: the same
        /// internal field surface the native <c>Write()</c>/<c>Read()</c>
        /// persist — ordered active/inactive object lists plus the pending
        /// <c>guidList</c> that <c>processGuids</c> resolves.
        /// </summary>
        private sealed class SelectButtonDouble : GH_GeometryPipeline
        {
#pragma warning disable SA1401 // Fields should be private — mirrors the real layout
            internal List<IGH_ActiveObject> ActiveObjects = new List<IGH_ActiveObject>();
            internal List<IGH_DocumentObject> InactiveObjects = new List<IGH_DocumentObject>();
            internal List<Guid> guidList = new List<Guid>();
#pragma warning restore SA1401

            internal bool ProcessGuidsCalled;

            /// <summary>Mirrors the private <c>processGuids()</c> hook.</summary>
            private void processGuids()
            {
                this.ProcessGuidsCalled = true;
            }
        }

        [Fact]
        public void Metahopper_BuildSurface_RequiresVerifiedShape()
        {
            Assert.Null(MetahopperHandler.BuildSurface(typeof(GH_DialKnob)));

            var surface = MetahopperHandler.BuildSurface(typeof(SelectButtonDouble));
            Assert.NotNull(surface);
            Assert.NotNull(surface!.ProcessGuids);
        }

        [Fact]
        public void Metahopper_CanHandle_RequiresSelectButtonBaseType()
        {
            var handler = new MetahopperHandler();

            // The stand-in mirrors the field surface but not the
            // MetaHopper.MH_SelectButtonComponent base-type name.
            Assert.False(handler.CanHandle(new SelectButtonDouble()));
            Assert.False(handler.CanHandle(new GH_DialKnob()));
        }

        [Fact]
        public void Metahopper_CapturesActiveThenInactiveSelectionAsGuids()
        {
            var activeA = new Param_Integer();
            var activeB = new Param_Integer();
            var inactive = new Param_Integer();

            var source = new SelectButtonDouble();
            source.ActiveObjects.Add(activeA);
            source.ActiveObjects.Add(activeB);
            source.InactiveObjects.Add(inactive);
            source.InactiveObjects.Add(activeA); // duplicate — native union dedupes

            var handler = new MetahopperHandler();
            var component = new GhJsonComponent { Name = "Get Selected Objects" };
            handler.Serialize(source, component);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions![MetahopperHandler_ExtensionKey]);
            var selection = Assert.IsType<JArray>(payload["selection"]);
            Assert.Equal(
                new[]
                {
                    activeA.InstanceGuid.ToString(),
                    activeB.InstanceGuid.ToString(),
                    inactive.InstanceGuid.ToString(),
                },
                selection.Select(t => t!.Value<string>()).ToArray());
        }

        [Fact]
        public void Metahopper_ConvertLinkGuidsToIds_RewritesAndDropsOutsideLinks()
        {
            var inside = new Param_Integer();
            var outside = new Param_Integer();
            var inside2 = new Param_Integer();

            var component = new GhJsonComponent
            {
                Name = "Bake Object",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [MetahopperHandler_ExtensionKey] = new JObject
                        {
                            ["selection"] = new JArray(
                                inside.InstanceGuid.ToString(),
                                outside.InstanceGuid.ToString(),
                                inside2.InstanceGuid.ToString()),
                        },
                    },
                },
            };

            var guidToId = new Dictionary<Guid, int>
            {
                [inside.InstanceGuid] = 3,
                [inside2.InstanceGuid] = 7,
            };

            new MetahopperHandler().ConvertLinkGuidsToIds(component, guidToId);

            var payload = Assert.IsType<JObject>(
                component.ComponentState.Extensions[MetahopperHandler_ExtensionKey]);
            var ids = Assert.IsType<JArray>(payload["selection"]);
            Assert.Equal(new[] { 3, 7 }, ids.Select(t => t!.Value<int>()).ToArray());
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("outside the captured set"));
        }

        [Fact]
        public void Metahopper_ApplyDocumentLinks_FillsPendingGuidListAndProcesses()
        {
            var target1 = new Param_Integer();
            var target2 = new Param_Integer();
            var idToObject = new Dictionary<int, IGH_DocumentObject>
            {
                [3] = target1,
                [7] = target2,
            };

            var component = RoundTrip(new GhJsonComponent
            {
                Name = "Get Selected Objects",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [MetahopperHandler_ExtensionKey] = new JObject
                        {
                            ["selection"] = new JArray(3, 7, 42),
                        },
                    },
                },
            });

            var obj = new SelectButtonDouble();
            new MetahopperHandler().ApplyDocumentLinks(component, obj, idToObject);

            Assert.Equal(
                new[] { target1.InstanceGuid, target2.InstanceGuid },
                obj.guidList.ToArray());
            Assert.True(obj.ProcessGuidsCalled);
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("did not resolve to placed objects"));
        }

        [Fact]
        public void Metahopper_Serialize_UnverifiedSurface_WarnsAndSkips()
        {
            var component = new GhJsonComponent { Name = "Impersonator" };
            new MetahopperHandler().Serialize(new GH_DialKnob(), component);

            Assert.True(component.ComponentState?.Extensions == null ||
                !component.ComponentState.Extensions.ContainsKey(MetahopperHandler_ExtensionKey));
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("reflection surface"));
        }

        // ─────────────────────────── Urbano ───────────────────────────

        /// <summary>
        /// Stand-in for <c>Urbano.Grasshopper.ADPAbstractComponent</c>: the
        /// same archive contract — <c>Write()</c> emits the top-level
        /// <c>Persona</c> string item, <c>Read()</c> consumes it.
        /// </summary>
        private sealed class UrbanoAdpDouble : GH_Component
        {
            internal UrbanoAdpDouble()
                : base("Load ADP", "ADP", "stand-in ADP component", "Test", "Urbano")
            {
            }

            internal string Persona = string.Empty;

            public override Guid ComponentGuid => new Guid("7a3c7ec0-0000-4000-8000-0000000000ad");

            protected override void RegisterInputParams(GH_InputParamManager pManager)
            {
            }

            protected override void RegisterOutputParams(GH_OutputParamManager pManager)
            {
            }

            protected override void SolveInstance(IGH_DataAccess da)
            {
            }

            public override bool Write(GH_IWriter writer)
            {
                try
                {
                    base.Write(writer);
                }
                catch
                {
                    // The SDK base items need a live document server off-Rhino;
                    // the double only mirrors the custom item contract.
                }

                writer.SetString("Persona", this.Persona);
                return true;
            }

            public override bool Read(GH_IReader reader)
            {
                // Intentionally not calling base.Read: GH_Component.Read →
                // GH_ComponentParamServer.ReadAllParameterData resolves param
                // type GUIDs through Instances.ComponentServer, which is
                // unavailable off-Rhino (a hang when the seeded archive lists
                // params, an exception otherwise — neither helps the double).
                if (reader.ItemExists("Persona"))
                {
                    this.Persona = reader.GetString("Persona");
                }

                return true;
            }
        }

        /// <summary>
        /// Stand-in for the Urbano <c>ga</c> multi-select param family:
        /// <c>GH_PersistentParam&lt;GH_String&gt;</c> base plus the public
        /// <c>Dictionary&lt;string,bool&gt;</c> option field; <c>Write()</c>
        /// persists the <c>Value</c> CSV of selected keys. The private
        /// <c>n()</c> mirrors the refresh hook the native <c>Read()</c> calls.
        /// </summary>
        private sealed class MultiSelectParamDouble : Param_String
        {
#pragma warning disable CS0649, SA1401 // mirrors the real layout (b is unused state)
            public Dictionary<string, bool> a = new Dictionary<string, bool>();
            public Action<bool>? b;
#pragma warning restore CS0649, SA1401

            internal bool RefreshCalled;

            public override bool Write(GH_IWriter writer)
            {
                try
                {
                    base.Write(writer);
                }
                catch
                {
                    // Off-Rhino the SDK base items are unavailable; the double
                    // only mirrors the custom 'Value' contract.
                }

                writer.SetString("Value", string.Join(",", this.a.Where(kv => kv.Value).Select(kv => kv.Key)));
                return true;
            }

            private void n()
            {
                this.RefreshCalled = true;
            }
        }

        /// <summary>
        /// Stand-in for the Urbano <c>gd</c> toggle param family:
        /// <c>GH_PersistentParam&lt;GH_Boolean&gt;</c> base plus the public
        /// <c>Boolean</c> field and the <c>Action&lt;bool&gt;</c> change
        /// callback; <c>Write()</c> persists the <c>Value</c> boolean.
        /// </summary>
        private sealed class ToggleParamDouble : Param_Boolean
        {
#pragma warning disable SA1401 // Fields should be private — mirrors the real layout
            public bool a;
            public Action<bool>? b;
#pragma warning restore SA1401

            public override bool Write(GH_IWriter writer)
            {
                try
                {
                    base.Write(writer);
                }
                catch
                {
                    // Off-Rhino the SDK base items are unavailable; the double
                    // only mirrors the custom 'Value' contract.
                }

                writer.SetBoolean("Value", this.a);
                return true;
            }
        }

        [Fact]
        public void Urbano_CanHandle_RequiresUrbanoAssembly()
        {
            var handler = new UrbanoHandler();

            // The stand-in mirrors the archive surface but lives in the test
            // assembly, not 'Urbano'.
            Assert.False(handler.CanHandle(new UrbanoAdpDouble()));
            Assert.False(handler.CanHandle(new GH_DialKnob()));
        }

        [Fact]
        public void Urbano_CapturesItemsAndParameterValuesFromNativeWrite()
        {
            var multiSelect = new MultiSelectParamDouble { Name = "Load ADP Data" };
            multiSelect.a["Manhattan, NYC - Weekday (24hr)"] = true;
            multiSelect.a["Walkscore"] = true;
            multiSelect.a["Disabled"] = false;

            var toggle = new ToggleParamDouble { Name = "Normalize", a = true };

            var source = new UrbanoAdpDouble { Persona = "Work,0.5\nHome,0.7" };
            source.Params.Input.Add(multiSelect);
            source.Params.Input.Add(toggle);

            var handler = new UrbanoHandler();
            var component = new GhJsonComponent { Name = "Load ADP" };
            handler.Serialize(source, component);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions![UrbanoHandler_ExtensionKey]);
            var items = Assert.IsType<JObject>(payload["items"]);
            Assert.Equal("Work,0.5\nHome,0.7", items["Persona"]!.Value<string>());

            var parameters = Assert.IsType<JObject>(payload["parameters"]);
            Assert.Equal(
                "Manhattan, NYC - Weekday (24hr),Walkscore",
                parameters["Load ADP Data"]!.Value<string>());
            Assert.True(parameters["Normalize"]!.Value<bool>());
        }

        [Fact]
        public void Urbano_ReplayItems_InvokesNativeReadAndSkipsUnknownKeys()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "Load ADP",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [UrbanoHandler_ExtensionKey] = new JObject
                        {
                            ["items"] = new JObject
                            {
                                ["Persona"] = "Restored,1.0",
                                ["NickName"] = "injected", // not whitelisted
                            },
                        },
                    },
                },
            });

            var target = new UrbanoAdpDouble { Persona = "original", NickName = "safe" };
            new UrbanoHandler().Deserialize(component, target);

            Assert.Equal("Restored,1.0", target.Persona);
            Assert.Equal("safe", target.NickName);
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("outside the verified whitelist"));
        }

        [Fact]
        public void Urbano_MultiSelectParam_ReplacesWholeSelectionSet()
        {
            var param = new MultiSelectParamDouble();
            param.a["Keep"] = false;
            param.a["Drop"] = true;
            param.a["Add"] = false;

            Assert.True(UrbanoHandler.TryApplyParameterValue(param, new JValue("Keep,Add"), out var error));

            Assert.True(param.a["Keep"]);
            Assert.False(param.a["Drop"]);
            Assert.True(param.a["Add"]);
            Assert.True(param.RefreshCalled);
            Assert.Equal(string.Empty, error);
        }

        [Fact]
        public void Urbano_ToggleParam_SetsFieldAndInvokesCallback()
        {
            var param = new ToggleParamDouble { a = false };
            bool? observed = null;
            param.b = value => observed = value;

            Assert.True(UrbanoHandler.TryApplyParameterValue(param, new JValue(true), out _));

            Assert.True(param.a);
            Assert.Equal(true, observed);
        }

        [Fact]
        public void Urbano_ApplyParameterValue_WrongShapeOrToken_ReportsError()
        {
            var toggle = new ToggleParamDouble();

            // A string token requires the Dictionary<string,bool> option field.
            Assert.False(UrbanoHandler.TryApplyParameterValue(toggle, new JValue("a,b"), out var error));
            Assert.Contains("option field", error);

            // An integer token matches neither family.
            Assert.False(UrbanoHandler.TryApplyParameterValue(toggle, new JValue(5), out var error2));
            Assert.Contains("string (option list) or boolean", error2);
        }

        [Fact]
        public void Urbano_Parameters_UnmatchedName_Warns()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "Load ADP",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [UrbanoHandler_ExtensionKey] = new JObject
                        {
                            ["parameters"] = new JObject { ["NoSuchParam"] = "x" },
                        },
                    },
                },
            });

            var target = new UrbanoAdpDouble();
            new UrbanoHandler().Deserialize(component, target);

            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("no input parameter named 'NoSuchParam'"));
        }

        [Fact]
        public void Urbano_ParsedDocumentRoundTrip_RestoresItemsAndParameters()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "Load ADP",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [UrbanoHandler_ExtensionKey] = new JObject
                        {
                            ["items"] = new JObject { ["Persona"] = "Cycle,0.9" },
                            ["parameters"] = new JObject
                            {
                                ["Load ADP Data"] = "Keep",
                                ["Normalize"] = true,
                            },
                        },
                    },
                },
            });

            var multiSelect = new MultiSelectParamDouble { Name = "Load ADP Data" };
            multiSelect.a["Keep"] = false;
            multiSelect.a["Drop"] = true;
            var toggle = new ToggleParamDouble { Name = "Normalize", a = false };

            var target = new UrbanoAdpDouble { Persona = "stale" };
            target.Params.Input.Add(multiSelect);
            target.Params.Input.Add(toggle);

            new UrbanoHandler().Deserialize(component, target);

            Assert.Equal("Cycle,0.9", target.Persona);
            Assert.True(multiSelect.a["Keep"]);
            Assert.False(multiSelect.a["Drop"]);
            Assert.True(toggle.a);
        }

        // ─────────────────────────── GroupToggler contract ───────────────────────────

        /// <summary>
        /// Stand-in for <c>MetaHopper.GroupToggler</c>: the same three internal
        /// boolean fields the native <c>Write()</c> persists, plus the private
        /// <c>updateAttributes</c> resync hook.
        /// </summary>
        private sealed class GroupTogglerDouble : Param_Boolean
        {
#pragma warning disable CS0649, CS0169, SA1401 // mirrors the real layout
            internal bool enabled;
            internal bool toggleVisible;
            internal bool toggleActive;
#pragma warning restore CS0649, CS0169, SA1401

            internal bool AttributesSynced;

            private void updateAttributes()
            {
                this.AttributesSynced = true;
            }
        }

        [Fact]
        public void GroupTogglerContract_BuildMembers_RequiresVerifiedShape()
        {
            Assert.Null(GenericStateMemberRegistry.BuildGroupTogglerMembers(typeof(GH_DialKnob)));

            var members = GenericStateMemberRegistry.BuildGroupTogglerMembers(typeof(GroupTogglerDouble));
            Assert.NotNull(members);
            Assert.Equal(
                new[] { "Enabled", "ToggleVisible", "ToggleActive" },
                members!.Select(m => m.Name).ToArray());
        }

        [Fact]
        public void GroupTogglerContract_ParsedDocumentRoundTrip_RestoresMembers()
        {
            var members = GenericStateMemberRegistry.BuildGroupTogglerMembers(typeof(GroupTogglerDouble));
            Assert.NotNull(members);
            GenericStateMemberRegistry.Register(typeof(GroupTogglerDouble), members!);

            var source = new GroupTogglerDouble { enabled = true, toggleVisible = true, toggleActive = false };

            var handler = new GenericStateHandler();
            var component = new GhJsonComponent { Name = "Group Toggler" };
            handler.Serialize(source, component);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions!["gh.generic.state"]);
            var properties = Assert.IsType<JObject>(payload["properties"]);
            Assert.True(properties["Enabled"]!.Value<bool>());
            Assert.True(properties["ToggleVisible"]!.Value<bool>());
            Assert.False(properties["ToggleActive"]!.Value<bool>());

            var target = new GroupTogglerDouble();
            handler.Deserialize(RoundTrip(component), target);

            Assert.True(target.enabled);
            Assert.True(target.toggleVisible);
            Assert.False(target.toggleActive);
        }

        // ─────────────────────────── Human (human.valuelist) ───────────────────────────

        /// <summary>
        /// Stand-in for the current <c>Human.GH_ValueList</c>: the
        /// <c>ListMode</c> property plus the private
        /// <c>m_userItems</c> list of shared-SDK
        /// <see cref="GH_ValueListItem"/> objects.
        /// </summary>
        private sealed class HumanValueListDouble : Param_Integer
        {
#pragma warning disable SA1401 // fields mirror the real plugin layout
            private readonly List<GH_ValueListItem> m_userItems = new List<GH_ValueListItem>();
#pragma warning restore SA1401

            internal List<GH_ValueListItem> Items => this.m_userItems;

            public GH_ValueListMode ListMode { get; set; }
        }

        /// <summary>
        /// Stand-in for the plugin-internal <c>AH_ValueListItem</c> item type —
        /// the (string, string) ctor plus <c>Name</c>/<c>Expression</c> getters.
        /// </summary>
        public sealed class AhValueListItemDouble
        {
            public AhValueListItemDouble(string name, string expression)
            {
                this.Name = name;
                this.Expression = expression;
            }

            public string Name { get; }

            public string Expression { get; }
        }

        /// <summary>
        /// Stand-in for the deprecated <c>Human.Deprecated.GH_ValueList_old</c>:
        /// <c>UIMode</c> property, <c>m_index</c> single-selection field and
        /// the <c>m_values</c> list of plugin item objects.
        /// </summary>
        private sealed class HumanValueListOldDouble : Param_Integer
        {
#pragma warning disable CS0649, SA1401 // fields mirror the real plugin layout (written via reflection)
            private int m_index;
            private readonly List<AhValueListItemDouble> m_values = new List<AhValueListItemDouble>();
#pragma warning restore CS0649, SA1401

            internal List<AhValueListItemDouble> Values => this.m_values;

            internal int Index => this.m_index;

            public GH_ValueListMode UIMode { get; set; }
        }

        [Fact]
        public void Human_BuildSurface_RequiresVerifiedShape()
        {
            Assert.Null(HumanHandler.BuildSurface(typeof(GH_DialKnob)));
            Assert.NotNull(HumanHandler.BuildSurface(typeof(HumanValueListDouble)));
            Assert.NotNull(HumanHandler.BuildSurface(typeof(HumanValueListOldDouble)));
        }

        [Fact]
        public void Human_CapturesListModeItemsAndSelection()
        {
            var source = new HumanValueListDouble { ListMode = GH_ValueListMode.CheckList };
            source.Items.Add(new GH_ValueListItem("First", "1") { Selected = true });
            source.Items.Add(new GH_ValueListItem("Second", "2") { Selected = false });

            var handler = new HumanHandler();
            var component = new GhJsonComponent { Name = "Value List" };
            handler.Serialize(source, component);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions![HumanHandler_ExtensionKey]);
            Assert.Equal("CheckList", payload["listMode"]!.Value<string>());
            var items = Assert.IsType<JArray>(payload["items"]);
            Assert.Equal(2, items.Count);
            Assert.Equal("First", items[0]!["name"]!.Value<string>());
            Assert.Equal("1", items[0]!["expression"]!.Value<string>());
            Assert.True(items[0]!["selected"]!.Value<bool>());
            Assert.False(items[1]!["selected"]!.Value<bool>());
            Assert.Null(payload["selectedIndex"]);
        }

        [Fact]
        public void Human_CapturesDeprecatedVariantWithSelectedIndex()
        {
            var source = new HumanValueListOldDouble { UIMode = GH_ValueListMode.DropDown };
            source.Values.Add(new AhValueListItemDouble("A", "x"));

            var handler = new HumanHandler();
            var component = new GhJsonComponent { Name = "Value List" };
            handler.Serialize(source, component);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions![HumanHandler_ExtensionKey]);
            Assert.Equal("DropDown", payload["listMode"]!.Value<string>());
            Assert.Equal(0, payload["selectedIndex"]!.Value<int>());
            var items = Assert.IsType<JArray>(payload["items"]);
            Assert.Single(items);
            Assert.Null(items[0]!["selected"]);
        }

        [Fact]
        public void Human_ParsedRoundTrip_RestoresCurrentVariant()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "Value List",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [HumanHandler_ExtensionKey] = new JObject
                        {
                            ["listMode"] = "CheckList",
                            ["items"] = new JArray(
                                new JObject { ["name"] = "First", ["expression"] = "1", ["selected"] = true },
                                new JObject { ["name"] = "Second", ["expression"] = "2" },
                                new JObject { ["name"] = 42 }), // malformed — skipped
                        },
                    },
                },
            });

            var target = new HumanValueListDouble { ListMode = GH_ValueListMode.Sequence };
            target.Items.Add(new GH_ValueListItem("Stale", "0"));

            new HumanHandler().Deserialize(component, target);

            Assert.Equal(GH_ValueListMode.CheckList, target.ListMode);
            Assert.Equal(2, target.Items.Count);
            Assert.Equal("First", target.Items[0].Name);
            Assert.Equal("1", target.Items[0].Expression);
            Assert.True(target.Items[0].Selected);
            Assert.False(target.Items[1].Selected);
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("malformed human.valuelist item"));
        }

        [Fact]
        public void Human_ParsedRoundTrip_RestoresDeprecatedVariant()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "Value List",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [HumanHandler_ExtensionKey] = new JObject
                        {
                            ["listMode"] = "DropDown",
                            ["selectedIndex"] = 1,
                            ["items"] = new JArray(
                                new JObject { ["name"] = "A", ["expression"] = "x" },
                                new JObject { ["name"] = "B", ["expression"] = "y" }),
                        },
                    },
                },
            });

            var target = new HumanValueListOldDouble();
            new HumanHandler().Deserialize(component, target);

            Assert.Equal(GH_ValueListMode.DropDown, target.UIMode);
            Assert.Equal(1, target.Index);
            Assert.Equal(2, target.Values.Count);
            Assert.Equal("B", target.Values[1].Name);
            Assert.Equal("y", target.Values[1].Expression);
        }

        [Fact]
        public void Human_InvalidPayload_LeavesStateUntouched()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "Value List",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [HumanHandler_ExtensionKey] = new JObject
                        {
                            ["listMode"] = "NotAMode",
                            ["items"] = new JArray(new JObject { ["name"] = "A", ["expression"] = "x" }),
                        },
                    },
                },
            });

            var target = new HumanValueListDouble { ListMode = GH_ValueListMode.Sequence };
            target.Items.Add(new GH_ValueListItem("Keep", "0"));

            new HumanHandler().Deserialize(component, target);

            Assert.Equal(GH_ValueListMode.Sequence, target.ListMode);
            Assert.Single(target.Items);
            Assert.Equal("Keep", target.Items[0].Name);
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("malformed human.valuelist payload"));
        }

        // ─────────────────── Human / LunchBox generic-state contracts ───────────────────

        /// <summary>
        /// Stand-in for the Human to-screen family: a private boolean field,
        /// the <c>ViewportFilter</c> property whose restore sink is the
        /// private backing field, and the <c>UpdateMenu</c> resync hook.
        /// </summary>
        private sealed class ToScreenDouble : GH_Component
        {
            internal ToScreenDouble()
                : base("To Screen", "ToScreen", "stand-in to-screen component", "Test", "Human")
            {
            }

#pragma warning disable CS0649, SA1401 // mirrors the real plugin layout
            internal bool m_scWithvp;
            internal string _ViewportFilter = string.Empty;
#pragma warning restore CS0649, SA1401

            public string ViewportFilter
            {
                get => this._ViewportFilter;
                set => this._ViewportFilter = value;
            }

            internal bool MenuSynced { get; private set; }

            public override Guid ComponentGuid => new Guid("7a3c7ec0-0000-4000-8000-00000000b001");

            protected override void RegisterInputParams(GH_InputParamManager pManager)
            {
            }

            protected override void RegisterOutputParams(GH_OutputParamManager pManager)
            {
            }

            protected override void SolveInstance(IGH_DataAccess da)
            {
            }

            private void UpdateMenu()
            {
                this.MenuSynced = true;
            }
        }

        /// <summary>
        /// Stand-in for the LunchBox CSV/Excel/Text reader family: the
        /// persisted <c>_asRows</c> flag plus the
        /// <c>_asColumns</c>/<c>_dataStruct</c> mirrors and the
        /// <c>AssignMessage</c> hook the native <c>Read()</c> runs.
        /// </summary>
        private sealed class LunchBoxReaderDouble : GH_Component
        {
            internal LunchBoxReaderDouble()
                : base("CSV Read", "CSVRead", "stand-in LunchBox reader", "Test", "LunchBox")
            {
            }

#pragma warning disable CS0649, SA1401 // mirrors the real plugin layout
            internal bool _asRows;
            internal bool _asColumns;
            internal string _dataStruct = string.Empty;
#pragma warning restore CS0649, SA1401

            internal bool MessageAssigned { get; private set; }

            public override Guid ComponentGuid => new Guid("7a3c7ec0-0000-4000-8000-00000000b002");

            protected override void RegisterInputParams(GH_InputParamManager pManager)
            {
            }

            protected override void RegisterOutputParams(GH_OutputParamManager pManager)
            {
            }

            protected override void SolveInstance(IGH_DataAccess da)
            {
            }

            private void AssignMessage()
            {
                this.MessageAssigned = true;
            }
        }

        /// <summary>Plugin-enum stand-in for the enum-typed member specs.</summary>
        private enum PluginMode
        {
            Alpha,
            Beta,
        }

        /// <summary>
        /// Stand-in for a late-bound enum member (HumanUI
        /// <c>childStatus</c>/<c>buttonStyle</c> shape): a private enum field
        /// plus a resync hook.
        /// </summary>
        private sealed class EnumFieldDouble : Param_Integer
        {
#pragma warning disable CS0649, SA1401 // mirrors the real plugin layout
            internal PluginMode winChildStatus;
#pragma warning restore CS0649, SA1401

            internal bool MenuSynced { get; private set; }

            private void UpdateMenu()
            {
                this.MenuSynced = true;
            }
        }

        private static readonly GenericStateMemberRegistry.LateBoundMemberSpec[] ToScreenSpec =
        {
            GenericStateMemberRegistry.LateBoundMemberSpec.Field("m_scWithvp", "m_scWithvp", typeof(bool)),
            GenericStateMemberRegistry.LateBoundMemberSpec.PropToField("viewportFilter", "ViewportFilter", "_ViewportFilter", typeof(string)),
        };

        [Fact]
        public void LateBoundMembers_Build_RequiresVerifiedShape()
        {
            Assert.Null(GenericStateMemberRegistry.BuildLateBoundMembers(typeof(GH_DialKnob), ToScreenSpec));
            Assert.Null(GenericStateMemberRegistry.BuildLateBoundMembers(
                typeof(ToScreenDouble),
                new[]
                {
                    GenericStateMemberRegistry.LateBoundMemberSpec.Field("missing", "no_such_field", typeof(bool)),
                }));

            var members = GenericStateMemberRegistry.BuildLateBoundMembers(
                typeof(ToScreenDouble), ToScreenSpec, "UpdateMenu");
            Assert.NotNull(members);
            Assert.Equal(new[] { "m_scWithvp", "viewportFilter" }, members!.Select(m => m.Name).ToArray());
        }

        [Fact]
        public void LateBoundMembers_RoundTrip_RestoresFieldsAndRunsHook()
        {
            var members = GenericStateMemberRegistry.BuildLateBoundMembers(
                typeof(ToScreenDouble), ToScreenSpec, "UpdateMenu");
            Assert.NotNull(members);
            GenericStateMemberRegistry.Register(typeof(ToScreenDouble), members!);

            var source = new ToScreenDouble { m_scWithvp = true, _ViewportFilter = "Top" };
            var handler = new GenericStateHandler();
            var component = new GhJsonComponent { Name = "To Screen" };
            handler.Serialize(source, component);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions!["gh.generic.state"]);
            var properties = Assert.IsType<JObject>(payload["properties"]);
            Assert.True(properties["m_scWithvp"]!.Value<bool>());
            Assert.Equal("Top", properties["viewportFilter"]!.Value<string>());

            var target = new ToScreenDouble();
            handler.Deserialize(RoundTrip(component), target);

            Assert.True(target.m_scWithvp);
            Assert.Equal("Top", target._ViewportFilter);
            Assert.True(target.MenuSynced);
        }

        [Fact]
        public void LateBoundMembers_EnumField_SerializesByName()
        {
            var specs = new[]
            {
                GenericStateMemberRegistry.LateBoundMemberSpec.Field("ChildStatus", "winChildStatus", null),
            };
            var members = GenericStateMemberRegistry.BuildLateBoundMembers(
                typeof(EnumFieldDouble), specs, "UpdateMenu");
            Assert.NotNull(members);
            GenericStateMemberRegistry.Register(typeof(EnumFieldDouble), members!);

            var source = new EnumFieldDouble { winChildStatus = PluginMode.Beta };
            var handler = new GenericStateHandler();
            var component = new GhJsonComponent { Name = "Launch Window" };
            handler.Serialize(source, component);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions!["gh.generic.state"]);
            var properties = Assert.IsType<JObject>(payload["properties"]);
            Assert.Equal("Beta", properties["ChildStatus"]!.Value<string>());

            var target = new EnumFieldDouble();
            handler.Deserialize(RoundTrip(component), target);

            Assert.Equal(PluginMode.Beta, target.winChildStatus);
            Assert.True(target.MenuSynced);
        }

        [Fact]
        public void LunchBoxDataStruct_Member_MirrorsDerivedFieldsAndRunsHook()
        {
            var members = GenericStateMemberRegistry.BuildLunchBoxDataStructMembers(
                typeof(LunchBoxReaderDouble), "_asRows", "_asColumns", "_dataStruct", "Output Rows", "Output Columns");
            Assert.NotNull(members);
            Assert.Single(members!);
            Assert.Equal("DataStruct", members![0].Name);
            GenericStateMemberRegistry.Register(typeof(LunchBoxReaderDouble), members!);

            var source = new LunchBoxReaderDouble { _asRows = false, _asColumns = true, _dataStruct = "Output Columns" };
            var handler = new GenericStateHandler();
            var component = new GhJsonComponent { Name = "CSV Read" };
            handler.Serialize(source, component);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions!["gh.generic.state"]);
            var properties = Assert.IsType<JObject>(payload["properties"]);
            Assert.False(properties["DataStruct"]!.Value<bool>());

            var target = new LunchBoxReaderDouble { _asRows = true, _asColumns = false, _dataStruct = "Output Rows" };
            handler.Deserialize(RoundTrip(component), target);

            Assert.False(target._asRows);
            Assert.True(target._asColumns);
            Assert.Equal("Output Columns", target._dataStruct);
            Assert.True(target.MessageAssigned);
        }

        // ─────────────────────────── Ladybug Tools ───────────────────────────

        /// <summary>
        /// Stand-in for <c>LadybugGrasshopper.Ladybug_ImageViewer</c> (the only
        /// component with persisted state in Ladybug.Grasshopper.gha): the
        /// public fields the native <c>Write()</c> emits as <c>scale</c>,
        /// <c>DisableClickable</c> and <c>SaveImgWithCoords</c>. The contract
        /// restores <c>ifSaveThis</c> — the field the flag semantically maps
        /// to — rather than reproducing the native <c>Read()</c> bug that
        /// writes <c>SaveImgWithCoords</c> into <c>DisableClickable</c>.
        /// </summary>
        private sealed class LadybugImageViewerDouble : GH_Component
        {
            internal LadybugImageViewerDouble()
                : base("Image Viewer", "ImgViewer", "stand-in Ladybug image viewer", "Test", "Ladybug")
            {
            }

#pragma warning disable SA1401 // public fields mirror the real plugin layout
            public double Scale;
            public bool DisableClickable;
            public bool ifSaveThis;
#pragma warning restore SA1401

            public override Guid ComponentGuid => new Guid("7a3c7ec0-0000-4000-8000-00000000c001");

            protected override void RegisterInputParams(GH_InputParamManager pManager)
            {
            }

            protected override void RegisterOutputParams(GH_OutputParamManager pManager)
            {
            }

            protected override void SolveInstance(IGH_DataAccess da)
            {
            }
        }

        private static readonly GenericStateMemberRegistry.LateBoundMemberSpec[] LadybugImageViewerSpec =
        {
            GenericStateMemberRegistry.LateBoundMemberSpec.Field("Scale", "Scale", typeof(double)),
            GenericStateMemberRegistry.LateBoundMemberSpec.Field("DisableClickable", "DisableClickable", typeof(bool)),
            GenericStateMemberRegistry.LateBoundMemberSpec.Field("SaveImgWithCoords", "ifSaveThis", typeof(bool)),
        };

        [Fact]
        public void LadybugImageViewerContract_Build_RequiresVerifiedShape()
        {
            Assert.Null(GenericStateMemberRegistry.BuildLateBoundMembers(
                typeof(GH_DialKnob), LadybugImageViewerSpec));

            var members = GenericStateMemberRegistry.BuildLateBoundMembers(
                typeof(LadybugImageViewerDouble), LadybugImageViewerSpec);
            Assert.NotNull(members);
            Assert.Equal(
                new[] { "Scale", "DisableClickable", "SaveImgWithCoords" },
                members!.Select(m => m.Name).ToArray());
        }

        [Fact]
        public void LadybugImageViewerContract_RoundTrip_RestoresFields()
        {
            var members = GenericStateMemberRegistry.BuildLateBoundMembers(
                typeof(LadybugImageViewerDouble), LadybugImageViewerSpec);
            Assert.NotNull(members);
            GenericStateMemberRegistry.Register(typeof(LadybugImageViewerDouble), members!);

            var source = new LadybugImageViewerDouble { Scale = 2.5, DisableClickable = true, ifSaveThis = true };
            var handler = new GenericStateHandler();
            var component = new GhJsonComponent { Name = "Image Viewer" };
            handler.Serialize(source, component);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions!["gh.generic.state"]);
            var properties = Assert.IsType<JObject>(payload["properties"]);
            Assert.Equal(2.5, properties["Scale"]!.Value<double>());
            Assert.True(properties["DisableClickable"]!.Value<bool>());
            Assert.True(properties["SaveImgWithCoords"]!.Value<bool>());

            var target = new LadybugImageViewerDouble();
            handler.Deserialize(RoundTrip(component), target);

            Assert.Equal(2.5, target.Scale);
            Assert.True(target.DisableClickable);
            Assert.True(target.ifSaveThis);
        }

        /// <summary>
        /// Stand-in base class mirroring <c>ScriptingAncestorComponent</c> —
        /// the real GhPython base type that privately stores the output-GUID
        /// marshalling flag (<c>m_marshalOutputGuids</c>, native archive item
        /// <c>MarshalOutGuids</c>).
        /// </summary>
        private abstract class ScriptingAncestorDouble : GH_Component
        {
            protected ScriptingAncestorDouble(string name, string nickname, string description, string category, string subCategory)
                : base(name, nickname, description, category, subCategory)
            {
            }

#pragma warning disable CS0649, SA1401 // mirrors the real plugin layout
            private bool m_marshalOutputGuids;
#pragma warning restore CS0649, SA1401

            internal bool MarshalOutGuids
            {
                get => this.m_marshalOutputGuids;
                set => this.m_marshalOutputGuids = value;
            }
        }

        /// <summary>
        /// Stand-in for the old GhPython <c>ZuiPythonComponent</c> —
        /// GhPython.dll is not a compile-time reference, so the type name is
        /// the detection contract and the flag properties plus the inherited
        /// marshalling field mirror the persisted surface.
        /// </summary>
        private sealed class ZuiPythonComponent : ScriptingAncestorDouble
        {
            internal ZuiPythonComponent()
                : base("GhPython Script", "GhPython", "stand-in ZuiPython component", "Test", "Ladybug")
            {
            }

            public string Code { get; set; } = string.Empty;

            public bool HiddenCodeInput { get; set; }

            public bool HiddenOutOutput { get; set; }

            public bool IsAdvancedMode { get; set; }

            public bool InputIsPath { get; set; }

            internal int MaintenanceCount { get; private set; }

            public override Guid ComponentGuid => new Guid("7a3c7ec0-0000-4000-8000-00000000c003");

            // VariableParameterMaintenance lives on IGH_VariableParameterComponent
            // (not on GH_Component); the handler invokes it through reflection,
            // which resolves any public instance method by name.
            public void VariableParameterMaintenance()
            {
                this.MaintenanceCount++;
            }

            protected override void RegisterInputParams(GH_InputParamManager pManager)
            {
            }

            protected override void RegisterOutputParams(GH_OutputParamManager pManager)
            {
            }

            protected override void SolveInstance(IGH_DataAccess da)
            {
            }
        }

        [Fact]
        public void GhPython_CanonicalGuid_IsZuiPythonComponentTypeGuid()
        {
            var handler = new GhPythonScriptHandler();
            Assert.Equal(
                new Guid("410755b1-224a-4c1e-a407-bf32fb45ea7e"),
                handler.ComponentGuid);
            Assert.Equal(
                new Guid("410755b1-224a-4c1e-a407-bf32fb45ea7e"),
                ObjectHandlerRegistry.ResolveExtensionKeyToGuid("gh.ghpython"));
        }

        [Fact]
        public void GhPython_CanHandle_MatchesByTypeName()
        {
            var handler = new GhPythonScriptHandler();
            Assert.True(handler.CanHandle(new ZuiPythonComponent()));
            Assert.False(handler.CanHandle(new LadybugImageViewerDouble()));
        }

        [Fact]
        public void GhPython_Serialize_CapturesCodeAndZuiPythonFlags()
        {
            var source = new ZuiPythonComponent
            {
                Code = "a = x + y",
                HiddenCodeInput = true,
                HiddenOutOutput = true,
                InputIsPath = true,
                MarshalOutGuids = true,
            };

            var handler = new GhPythonScriptHandler();
            var component = new GhJsonComponent { Name = "LB Hourly Plot" };
            handler.Serialize(source, component);

            var data = Assert.IsType<Dictionary<string, object>>(
                component.ComponentState!.Extensions!["gh.ghpython"]);
            Assert.Equal("a = x + y", data["code"]);
            Assert.Equal(true, data["hideCodeInput"]);
            Assert.Equal(true, data["hideOutput"]);
            Assert.Equal(true, data["inputIsPath"]);
            Assert.Equal(true, data["marshalOutGuids"]);
            Assert.Equal(false, data["isAdvancedMode"]);
        }

        [Fact]
        public void GhPython_Deserialize_AppliesFlagsAndRunsMaintenance()
        {
            var handler = new GhPythonScriptHandler();
            var component = new GhJsonComponent
            {
                Name = "LB Hourly Plot",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        ["gh.ghpython"] = new Dictionary<string, object>
                        {
                            ["code"] = "a = x + y",
                            ["hideCodeInput"] = true,
                            ["hideOutput"] = true,
                            ["isAdvancedMode"] = false,
                            ["inputIsPath"] = true,
                            ["marshalOutGuids"] = true,
                        },
                    },
                },
            };

            var target = new ZuiPythonComponent();
            handler.Deserialize(component, target);

            Assert.Equal("a = x + y", target.Code);
            Assert.True(target.HiddenCodeInput);
            Assert.True(target.HiddenOutOutput);
            Assert.False(target.IsAdvancedMode);
            Assert.True(target.InputIsPath);
            Assert.True(target.MarshalOutGuids);
            Assert.True(target.MaintenanceCount > 0);
        }

        // ─────────────────────────── Weaverbird ───────────────────────────

        /// <summary>
        /// Stand-in for <c>WeaverbirdBeakCommon.ISubDBaseComponent</c>: a
        /// private field of a nested <c>DynamicPreviewMethods</c> enum — the
        /// shape the contract detects (the field name itself is deliberately
        /// different from the plugin's).
        /// </summary>
        private sealed class WeaverbirdSubDDouble : GH_Component
        {
            internal WeaverbirdSubDDouble()
                : base("SubD", "SubD", "stand-in Weaverbird SubD component", "Test", "Weaverbird")
            {
            }

            internal enum DynamicPreviewMethods
            {
                Unset,
                BlockAndCancel,
                ContinueAnyways,
                LowerDown,
            }

#pragma warning disable CS0649, SA1401 // mirrors the real plugin layout
            private DynamicPreviewMethods dynamicPreview_9;
#pragma warning restore CS0649, SA1401

            internal DynamicPreviewMethods PreviewLevel
            {
                get => this.dynamicPreview_9;
                set => this.dynamicPreview_9 = value;
            }

            public override Guid ComponentGuid => new Guid("7a3c7ec0-0000-4000-8000-00000000c002");

            protected override void RegisterInputParams(GH_InputParamManager pManager)
            {
            }

            protected override void RegisterOutputParams(GH_OutputParamManager pManager)
            {
            }

            protected override void SolveInstance(IGH_DataAccess da)
            {
            }
        }

        [Fact]
        public void WeaverbirdContract_Build_RequiresDynamicPreviewShape()
        {
            Assert.Null(GenericStateMemberRegistry.BuildWeaverbirdDynamicPreviewMembers(typeof(GH_DialKnob)));

            var members = GenericStateMemberRegistry.BuildWeaverbirdDynamicPreviewMembers(
                typeof(WeaverbirdSubDDouble));
            Assert.NotNull(members);
            var member = Assert.Single(members!);
            Assert.Equal("DynamicPreview", member.Name);
            Assert.True(member.ValueType.IsEnum);
        }

        [Fact]
        public void WeaverbirdContract_RoundTrip_RestoresEnumByName()
        {
            var members = GenericStateMemberRegistry.BuildWeaverbirdDynamicPreviewMembers(
                typeof(WeaverbirdSubDDouble));
            Assert.NotNull(members);
            GenericStateMemberRegistry.Register(typeof(WeaverbirdSubDDouble), members!);

            var source = new WeaverbirdSubDDouble
            {
                PreviewLevel = WeaverbirdSubDDouble.DynamicPreviewMethods.ContinueAnyways,
            };
            var handler = new GenericStateHandler();
            var component = new GhJsonComponent { Name = "SubD" };
            handler.Serialize(source, component);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions!["gh.generic.state"]);
            var properties = Assert.IsType<JObject>(payload["properties"]);
            Assert.Equal("ContinueAnyways", properties["DynamicPreview"]!.Value<string>());

            var target = new WeaverbirdSubDDouble();
            handler.Deserialize(RoundTrip(component), target);

            Assert.Equal(WeaverbirdSubDDouble.DynamicPreviewMethods.ContinueAnyways, target.PreviewLevel);
        }

        // ─────────────────────────── Wallacei (wallacei.solver) ───────────────────────────

        /// <summary>
        /// Stand-in for the Wallacei X engine: the real component GUID (the
        /// handler's dispatch contract) plus the verified top-level archive
        /// items — the CSV strings (<c>popGen</c>/<c>total</c>/…) and the
        /// <c>wlcDone</c> flag its native <c>Write()</c>/<c>Read()</c>
        /// exchange. An extra non-whitelisted item mirrors anything outside
        /// the verified surface.
        /// </summary>
        private class WallaceiEngineDouble : GH_Component
        {
            internal WallaceiEngineDouble()
                : base("Wallacei X", "Wallacei X", "stand-in Wallacei engine", "Test", "Wallacei")
            {
            }

            internal string PopGen = string.Empty;
            internal bool WlcDone;
            internal int ReadCalls;

            public override Guid ComponentGuid => WallaceiHandler.WallaceiGuid;

            protected override void RegisterInputParams(GH_InputParamManager pManager)
            {
            }

            protected override void RegisterOutputParams(GH_OutputParamManager pManager)
            {
            }

            protected override void SolveInstance(IGH_DataAccess da)
            {
            }

            public override bool Write(GH_IWriter writer)
            {
                try
                {
                    base.Write(writer);
                }
                catch
                {
                    // The SDK base items need a live document server off-Rhino;
                    // the double only mirrors the custom item contract.
                }

                writer.SetString("popGen", this.PopGen);
                writer.SetString("total", "90016");
                writer.SetBoolean("wlcDone", this.WlcDone);
                writer.SetString("rogue", "outside-the-whitelist");
                return true;
            }

            public override bool Read(GH_IReader reader)
            {
                try
                {
                    base.Read(reader);
                }
                catch
                {
                    // See Write: the double only mirrors the custom contract.
                }

                this.ReadCalls++;
                if (reader.ItemExists("popGen"))
                {
                    this.PopGen = reader.GetString("popGen");
                }

                if (reader.ItemExists("wlcDone"))
                {
                    this.WlcDone = reader.GetBoolean("wlcDone");
                }

                return true;
            }
        }

        /// <summary>Stand-in whose native <c>Read()</c> rejects the replay.</summary>
        private sealed class WallaceiRejectingDouble : WallaceiEngineDouble
        {
            public override bool Read(GH_IReader reader)
            {
                this.ReadCalls++;
                return false;
            }
        }

        [Fact]
        public void Wallacei_CanHandle_RequiresEngineGuid()
        {
            var handler = new WallaceiHandler();

            Assert.True(handler.CanHandle(new WallaceiEngineDouble()));
            Assert.False(handler.CanHandle(new GH_DialKnob()));
        }

        [Fact]
        public void Wallacei_CapturesWhitelistedItemsFromNativeWrite()
        {
            var source = new WallaceiEngineDouble { PopGen = "7052,7053", WlcDone = true };

            var handler = new WallaceiHandler();
            var component = new GhJsonComponent { Name = "Wallacei X" };
            handler.Serialize(source, component);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions![WallaceiHandler_ExtensionKey]);
            var items = Assert.IsType<JObject>(payload["items"]);
            Assert.Equal("7052,7053", items["popGen"]!.Value<string>());
            Assert.Equal("90016", items["total"]!.Value<string>());
            Assert.True(items["wlcDone"]!.Value<bool>());
            Assert.Null(items["rogue"]);
            Assert.Null(items["NickName"]);
        }

        [Fact]
        public void Wallacei_ReplayItems_InvokesNativeReadAndSkipsUnknown()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "Wallacei X",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [WallaceiHandler_ExtensionKey] = new JObject
                        {
                            ["items"] = new JObject
                            {
                                ["popGen"] = "1,2",
                                ["wlcDone"] = true,
                                ["total"] = 42, // wrong value type — skipped
                                ["NickName"] = "injected", // outside the whitelist — skipped
                            },
                        },
                    },
                },
            });

            var target = new WallaceiEngineDouble { PopGen = "stale", NickName = "safe" };
            new WallaceiHandler().Deserialize(component, target);

            Assert.Equal("1,2", target.PopGen);
            Assert.True(target.WlcDone);
            Assert.Equal("safe", target.NickName);
            Assert.Equal(1, target.ReadCalls);
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("outside the verified whitelist"));
        }

        [Fact]
        public void Wallacei_ParsedDocumentRoundTrip_RestoresItems()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "Wallacei X",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [WallaceiHandler_ExtensionKey] = new JObject
                        {
                            ["items"] = new JObject
                            {
                                ["popGen"] = "7,8",
                                ["total"] = "4",
                                ["wlcDone"] = false,
                            },
                        },
                    },
                },
            });

            var target = new WallaceiEngineDouble { PopGen = "stale", WlcDone = true };
            new WallaceiHandler().Deserialize(component, target);

            Assert.Equal("7,8", target.PopGen);
            Assert.False(target.WlcDone);
        }

        [Fact]
        public void Wallacei_ReadRejects_ReportsInvalidState()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "Wallacei X",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [WallaceiHandler_ExtensionKey] = new JObject
                        {
                            ["items"] = new JObject { ["popGen"] = "1,2" },
                        },
                    },
                },
            });

            var target = new WallaceiRejectingDouble();
            new WallaceiHandler().Deserialize(component, target);

            Assert.Equal(1, target.ReadCalls);
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("rejected the replayed archive items"));
        }

        // ─────────────────────────── Karamba (karamba.state) ───────────────────────────

        /// <summary>
        /// Stand-in for a Karamba element-creator component
        /// (<c>Component_CreateLineElement</c> shape): inherits the switcher
        /// base's <c>ExecuteParallel</c>/<c>EvalUnits</c> archive surface and
        /// adds its own <c>GuidGeneratorSeed</c> item. Its base-type chain
        /// contains <c>Karamba.GHopper.Utilities.UIWidgets.SwitcherBaseDouble</c>
        /// — the full-name contract the handler's family dispatch matches.
        /// </summary>
        private sealed class KarambaComponentDouble : Karamba.GHopper.Utilities.UIWidgets.SwitcherBaseDouble
        {
            internal KarambaComponentDouble()
                : base("Line to Beam", "LineToBeam", "stand-in Karamba element component")
            {
            }

            internal int Seed;

            public override Guid ComponentGuid => new Guid("7a3c7ec0-0000-4000-8000-00000000d00d");

            protected override void RegisterInputParams(GH_InputParamManager pManager)
            {
            }

            protected override void RegisterOutputParams(GH_OutputParamManager pManager)
            {
            }

            protected override void SolveInstance(IGH_DataAccess da)
            {
            }

            public override bool Write(GH_IWriter writer)
            {
                base.Write(writer);
                writer.SetInt32("GuidGeneratorSeed", this.Seed);
                return true;
            }

            public override bool Read(GH_IReader reader)
            {
                base.Read(reader);
                if (reader.ItemExists("GuidGeneratorSeed"))
                {
                    this.Seed = reader.GetInt32("GuidGeneratorSeed");
                }

                return true;
            }
        }

        /// <summary>
        /// Stand-in for a plain Karamba component writing only standard
        /// archive items — the delta is empty, so no extension is emitted.
        /// </summary>
        private sealed class BareKarambaDouble : Karamba.GHopper.Utilities.UIWidgets.SwitcherBaseDouble
        {
            internal BareKarambaDouble()
                : base("Bare", "Bare", "stand-in Karamba component with no custom state")
            {
            }

            public override Guid ComponentGuid => new Guid("7a3c7ec0-0000-4000-8000-00000000d00e");

            protected override void RegisterInputParams(GH_InputParamManager pManager)
            {
            }

            protected override void RegisterOutputParams(GH_OutputParamManager pManager)
            {
            }

            protected override void SolveInstance(IGH_DataAccess da)
            {
            }

            public override bool Write(GH_IWriter writer)
            {
                // Mirrors a Karamba component whose archive carries only the
                // standard surface — no custom items, no custom chunks.
                writer.SetString("Name", "Bare");
                writer.SetString("NickName", "Bare");
                writer.SetBoolean("Hidden", true);
                return true;
            }
        }

        [Fact]
        public void Karamba_CanHandle_MatchesUiWidgetsBaseChain()
        {
            var handler = new KarambaHandler();

            Assert.True(handler.CanHandle(new KarambaComponentDouble()));
            Assert.False(handler.CanHandle(new GH_DialKnob()));
            Assert.False(handler.CanHandle(new WallaceiEngineDouble()));
        }

        [Fact]
        public void Karamba_CapturesDelta_ExcludesStandardSurface()
        {
            var source = new KarambaComponentDouble { Seed = 313614065 };
            source.ExecuteParallel = true;
            source.Units.Add("LineToBeam");
            source.Units.Add("LineToTruss");

            var handler = new KarambaHandler();
            var component = new GhJsonComponent { Name = "Line to Beam" };
            handler.Serialize(source, component);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions![KarambaHandler_ExtensionKey]);
            var items = Assert.IsType<JObject>(payload["items"]);
            Assert.True(items["ExecuteParallel"]!.Value<bool>());
            Assert.Equal(313614065, items["GuidGeneratorSeed"]!.Value<int>());
            Assert.Null(items["Hidden"]);
            Assert.Null(items["NickName"]);

            var chunks = Assert.IsType<JArray>(payload["chunks"]);
            var eval = Assert.IsType<JObject>(Assert.Single(chunks));
            Assert.Equal("EvalUnits", eval["name"]!.Value<string>());
            var evalItems = Assert.IsType<JObject>(eval["items"]);
            Assert.Equal(2, evalItems["count"]!.Value<int>());
            var units = Assert.IsType<JArray>(eval["chunks"]);
            Assert.Equal(2, units.Count);
            Assert.Equal("unit", units[0]!["name"]!.Value<string>());
            Assert.Equal(0, units[0]!["index"]!.Value<int>());
            Assert.Equal("LineToBeam", units[0]!["items"]!["name"]!.Value<string>());
            Assert.Equal("LineToTruss", units[1]!["items"]!["name"]!.Value<string>());
        }

        [Fact]
        public void Karamba_EmptyDelta_EmitsNoExtension()
        {
            var handler = new KarambaHandler();
            var component = new GhJsonComponent { Name = "Bare" };
            handler.Serialize(new BareKarambaDouble(), component);

            Assert.True(component.ComponentState?.Extensions == null ||
                !component.ComponentState.Extensions.ContainsKey(KarambaHandler_ExtensionKey));
        }

        [Fact]
        public void Karamba_Replay_RestoresDeltaBlocksStandardAndSkipsMalformed()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "Line to Beam",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [KarambaHandler_ExtensionKey] = new JObject
                        {
                            ["items"] = new JObject
                            {
                                ["ExecuteParallel"] = true,
                                ["GuidGeneratorSeed"] = 313614065,
                                ["Hidden"] = false, // standard surface — blocked
                                ["bogus"] = JValue.CreateNull(), // malformed — skipped
                            },
                            ["chunks"] = new JArray
                            {
                                new JObject
                                {
                                    ["name"] = "EvalUnits",
                                    ["items"] = new JObject { ["count"] = 2 },
                                    ["chunks"] = new JArray
                                    {
                                        new JObject
                                        {
                                            ["name"] = "unit",
                                            ["index"] = 0,
                                            ["items"] = new JObject { ["name"] = "LineToBeam" },
                                            ["chunks"] = new JArray(),
                                        },
                                        new JObject
                                        {
                                            ["name"] = "unit",
                                            ["index"] = 1,
                                            ["items"] = new JObject { ["name"] = "LineToTruss" },
                                            ["chunks"] = new JArray(),
                                        },
                                    },
                                },
                                new JObject
                                {
                                    ["name"] = "Attributes", // standard surface — blocked
                                    ["items"] = new JObject { ["Bounds"] = 0 },
                                    ["chunks"] = new JArray(),
                                },
                            },
                        },
                    },
                },
            });

            var target = new KarambaComponentDouble();
            new KarambaHandler().Deserialize(component, target);

            Assert.True(target.ExecuteParallel);
            Assert.Equal(313614065, target.Seed);
            Assert.Equal(new[] { "LineToBeam", "LineToTruss" }, target.Units.ToArray());
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("skipped"));
        }

        [Fact]
        public void Karamba_Replay_MalformedPayload_ReportsInvalidState()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "Line to Beam",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [KarambaHandler_ExtensionKey] = new JObject
                        {
                            ["items"] = new JArray(), // must be an object
                        },
                    },
                },
            });

            var target = new KarambaComponentDouble();
            new KarambaHandler().Deserialize(component, target);

            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("malformed 'karamba.state' payload"));
        }

        [Fact]
        public void Karamba_Replay_NonKarambaTarget_ReportsUnexpectedTarget()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "Dial Knob",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [KarambaHandler_ExtensionKey] = new JObject
                        {
                            ["items"] = new JObject { ["ExecuteParallel"] = true },
                        },
                    },
                },
            });

            var target = new GH_DialKnob();
            new KarambaHandler().Deserialize(component, target);

            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("is not a Karamba component"));
        }

        // ─────────────────────────── ArchiveChunkProjection ───────────────────────────

        [Fact]
        public void ArchiveProjection_ProjectsAndRepopulatesMultiTypeChunk()
        {
            var source = new GH_LooseChunk("root");
            source.SetString("name", "v");
            source.SetBoolean("flag", true);
            source.SetInt32("count", 7);
            source.SetInt64("wide", 4_000_000_000L);
            source.SetDouble("ratio", 0.5);
            source.SetInt32("series", 0, 10);
            source.SetInt32("series", 1, 20);
            var child = source.CreateChunk("child", 2);
            child.SetString("x", "y");

            var projected = new JObject();
            var skipped = new List<string>();
            ArchiveChunkProjection.ProjectChunk(source, null, null, projected, skipped);

            Assert.Empty(skipped);
            var items = Assert.IsType<JObject>(projected["items"]);
            Assert.Equal("v", items["name"]!.Value<string>());
            Assert.True(items["flag"]!.Value<bool>());
            Assert.Equal(7, items["count"]!.Value<int>());
            Assert.Equal(4_000_000_000L, items["wide"]!["i64"]!.Value<long>());
            Assert.Equal(0.5, items["ratio"]!.Value<double>());
            Assert.Equal(new[] { 10, 20 }, items["series"]!.ToObject<int[]>());
            var chunks = Assert.IsType<JArray>(projected["chunks"]);
            var childObject = Assert.IsType<JObject>(Assert.Single(chunks));
            Assert.Equal("child", childObject["name"]!.Value<string>());
            Assert.Equal(2, childObject["index"]!.Value<int>());

            var rebuilt = new GH_LooseChunk("root");
            var skippedRepopulate = new List<string>();
            Assert.True(ArchiveChunkProjection.TryPopulateChunk(
                projected, rebuilt, "p", null, null, skippedRepopulate, out var error));
            Assert.Null(error);
            Assert.Empty(skippedRepopulate);

            var echo = new JObject();
            ArchiveChunkProjection.ProjectChunk(rebuilt, null, null, echo, new List<string>());
            Assert.True(JToken.DeepEquals(projected, echo));
        }

        [Fact]
        public void ArchiveProjection_SkipsUnprojectableAndNonContiguous()
        {
            var source = new GH_LooseChunk("root");
            source.SetGuid("ref", Guid.NewGuid()); // unprojectable type
            source.SetInt32("gap", 0, 1);
            source.SetInt32("gap", 2, 3); // non-contiguous index run
            source.SetDouble("nan", double.NaN); // non-finite

            var projected = new JObject();
            var skipped = new List<string>();
            ArchiveChunkProjection.ProjectChunk(source, null, null, projected, skipped);

            var items = Assert.IsType<JObject>(projected["items"]);
            Assert.Empty(items);
            Assert.Equal(new[] { "gap", "nan", "ref" }, skipped.OrderBy(s => s).ToArray());
        }

        [Fact]
        public void ArchiveProjection_Populate_SkipsBadEntriesAndAppliesRest()
        {
            var source = new JObject
            {
                ["items"] = new JObject
                {
                    ["good"] = "yes",
                    ["wide"] = new JObject { ["i64"] = 5_000_000_000L },
                    ["outOfRange"] = 5_000_000_000L, // exceeds Int32 without the i64 marker
                    ["filtered"] = true,
                    ["odd"] = new JObject { ["notI64"] = 1 },
                },
                ["chunks"] = new JArray
                {
                    new JObject
                    {
                        ["name"] = "child",
                        ["items"] = new JObject { ["n"] = 3 },
                        ["chunks"] = new JArray(),
                    },
                    new JValue("not-an-object"),
                },
            };

            var target = new GH_LooseChunk("root");
            var skipped = new List<string>();
            Assert.True(ArchiveChunkProjection.TryPopulateChunk(
                source,
                target,
                "p",
                name => name != "filtered",
                null,
                skipped,
                out var error));

            Assert.Null(error);

            // outOfRange + filtered + odd + the non-object chunk entry.
            Assert.Equal(4, skipped.Count);

            var echo = new JObject();
            ArchiveChunkProjection.ProjectChunk(target, null, null, echo, new List<string>());
            var items = Assert.IsType<JObject>(echo["items"]);
            Assert.Equal("yes", items["good"]!.Value<string>());
            Assert.Equal(5_000_000_000L, items["wide"]!["i64"]!.Value<long>());
            Assert.Equal(2, items.Count);
        }

        // ─────────────────────────── helpers ───────────────────────────

        private const string MetahopperHandler_ExtensionKey = "metahopper.selection";

        private const string UrbanoHandler_ExtensionKey = "urbano.state";

        private const string HumanHandler_ExtensionKey = "human.valuelist";

        private const string WallaceiHandler_ExtensionKey = "wallacei.solver";

        private const string KarambaHandler_ExtensionKey = "karamba.state";

        private const string IronbugHandler_ExtensionKey = "ironbug.state";

        // ─────────────────────────── Ironbug (ironbug.state) ───────────────────────────

        [Fact]
        public void Ironbug_CanHandle_MatchesComponentBaseChain()
        {
            var handler = new IronbugHandler();

            Assert.True(handler.CanHandle(new Ironbug.Grasshopper.Component.Ironbug_ObjParams()));
            Assert.True(handler.CanHandle(new Ironbug.Grasshopper.Component.Ironbug_HVACComponentDouble()));
            Assert.False(handler.CanHandle(new GH_DialKnob()));
            Assert.False(handler.CanHandle(new KarambaComponentDouble()));
        }

        [Fact]
        public void Ironbug_CapturesDelta_ExcludesStandardSurface()
        {
            var source = new Ironbug.Grasshopper.Component.Ironbug_ObjParams
            {
                FieldSetTypeName = "Ironbug.HVAC.LoopObjs.IB_FanConstantVolume_FieldSet",
            };

            var handler = new IronbugHandler();
            var component = new GhJsonComponent { Name = "IB_ObjParams" };
            handler.Serialize(source, component);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions![IronbugHandler_ExtensionKey]);
            var items = Assert.IsType<JObject>(payload["items"]);
            Assert.Equal("1.22.0.0", items["InstanceVersion"]!.Value<string>());
            Assert.Equal(
                "Ironbug.HVAC.LoopObjs.IB_FanConstantVolume_FieldSet",
                items["DataFieldSetType"]!.Value<string>());
            Assert.Null(items["Hidden"]);
            Assert.Null(items["NickName"]);
        }

        [Fact]
        public void Ironbug_Replay_RestoresDeltaAndBlocksStandard()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "IB_SaveOSModel",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [IronbugHandler_ExtensionKey] = new JObject
                        {
                            ["items"] = new JObject
                            {
                                ["OverrideMode"] = true,
                                ["_writeMode"] = 2,
                                ["Hidden"] = true, // standard surface — blocked
                            },
                        },
                    },
                },
            });

            var target = new Ironbug.Grasshopper.Component.Ironbug_SaveOSModelDouble();
            new IronbugHandler().Deserialize(component, target);

            Assert.True(target.OverrideMode);
            Assert.Equal(2, target.WriteMode);
        }

        [Fact]
        public void Ironbug_ObjParams_Reconcile_AddsDeclaredInputsFromFieldSet()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "IB_ObjParams",
                InputSettings = new List<GhJsonParameterSettings>
                {
                    new GhJsonParameterSettings { ParameterName = "Fan Efficiency" },
                    new GhJsonParameterSettings { ParameterName = "Pressure Rise" },
                },
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [IronbugHandler_ExtensionKey] = new JObject
                        {
                            ["items"] = new JObject
                            {
                                ["DataFieldSetType"] = "Ironbug.HVAC.LoopObjs.IB_FanConstantVolume_FieldSet",
                            },
                        },
                    },
                },
            });

            var target = new Ironbug.Grasshopper.Component.Ironbug_ObjParams();
            new IronbugHandler().Deserialize(component, target);

            Assert.Equal(2, target.Params.Input.Count);
            Assert.Equal("Fan Efficiency", target.Params.Input[0].Name);
            Assert.Equal("Pressure Rise", target.Params.Input[1].Name);
            Assert.True(target.AddFieldToParamCalled);
        }

        [Fact]
        public void Ironbug_ObjParams_MissingFieldSet_WarnsAndCreatesNothing()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "IB_ObjParams",
                InputSettings = new List<GhJsonParameterSettings>
                {
                    new GhJsonParameterSettings { ParameterName = "Fan Efficiency" },
                },
                // No ironbug.state payload — FieldSet can never be established.
            });

            var target = new Ironbug.Grasshopper.Component.Ironbug_ObjParams();
            new IronbugHandler().Deserialize(component, target);

            Assert.Empty(target.Params.Input);
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("FieldSet could not be established"));
        }

        [Fact]
        public void Ironbug_ObjParams_UnresolvedFieldName_Warns()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "IB_ObjParams",
                InputSettings = new List<GhJsonParameterSettings>
                {
                    new GhJsonParameterSettings { ParameterName = "Not A Field" },
                },
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [IronbugHandler_ExtensionKey] = new JObject
                        {
                            ["items"] = new JObject
                            {
                                ["DataFieldSetType"] = "Ironbug.HVAC.LoopObjs.IB_FanConstantVolume_FieldSet",
                            },
                        },
                    },
                },
            });

            var target = new Ironbug.Grasshopper.Component.Ironbug_ObjParams();
            new IronbugHandler().Deserialize(component, target);

            Assert.Empty(target.Params.Input);
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("match no field in its FieldSet"));
        }

        [Fact]
        public void Ironbug_OutputParams_Reconcile_AddsDeclaredVariablesAndFrequency()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "IB_OutputParams",
                InputSettings = new List<GhJsonParameterSettings>
                {
                    new GhJsonParameterSettings { ParameterName = "Zone Air Temperature" },
                    new GhJsonParameterSettings { ParameterName = "Fan Electric Power" },
                },
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [IronbugHandler_ExtensionKey] = new JObject
                        {
                            ["items"] = new JObject { ["_outputFrequency"] = 1 },
                        },
                    },
                },
            });

            var target = new Ironbug.Grasshopper.Component.Ironbug_OutputParams();
            new IronbugHandler().Deserialize(component, target);

            Assert.Equal(1, target.OutputFrequency);
            Assert.Equal(2, target.Params.Input.Count);
            Assert.Equal(
                new[] { "Fan Electric Power", "Zone Air Temperature" },
                target.Params.Input.Select(p => p.Name).OrderBy(n => n).ToArray());
        }

        [Fact]
        public void Ironbug_GenericVarParam_SkipsOwnedParamShape()
        {
            // The generic reconcile must not touch Ironbug param-shape
            // components — CanInsertParameter is always false there and any
            // grow attempt only produces a bogus grow-failed warning.
            var component = new GhJsonComponent
            {
                Name = "IB_ObjParams",
                InputSettings = new List<GhJsonParameterSettings>
                {
                    new GhJsonParameterSettings { ParameterName = "Fan Efficiency" },
                },
            };

            var target = new Ironbug.Grasshopper.Component.Ironbug_ObjParams();
            new VariableParametersHandler().Deserialize(component, target);

            Assert.Empty(target.Params.Input);
            Assert.True(component.Warnings == null || !component.Warnings.Any(w => w.Contains("could be created")));
        }

        [Fact]
        public void Ironbug_DupNum_Replay_ReregistersDuplicateInput()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "IB_Fan",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [IronbugHandler_ExtensionKey] = new JObject
                        {
                            ["items"] = new JObject { ["_dupNum"] = true },
                        },
                    },
                },
            });

            var target = new Ironbug.Grasshopper.Component.Ironbug_HVACComponentDouble();
            new IronbugHandler().Deserialize(component, target);

            Assert.True(target.DuplicateParamAdded);
        }

        private static GhJsonComponent RoundTrip(GhJsonComponent component)
        {
            var document = new GhJsonDocument(
                schema: null,
                metadata: null,
                components: new[] { component },
                connections: null,
                groups: null);
            return GhJson.FromJson(GhJson.ToJson(document)).Components.Single();
        }
    }
}

namespace Karamba.GHopper.Utilities.UIWidgets
{
    /// <summary>
    /// Stand-in for <c>Karamba.GHopper.Utilities.UIWidgets.GH_SwitcherComponent</c>
    /// — the Karamba widget base whose <c>Write()</c> persists
    /// <c>ExecuteParallel</c> plus the <c>EvalUnits</c> unit-menu chunk
    /// (<c>{count: i32, unit[i]: {name: string}}</c>). The namespace is the
    /// contract: <c>KarambaHandler</c> matches this full-name prefix in the
    /// base-type chain because the plugin is not a compile-time reference,
    /// so the double must carry the real family name.
    /// </summary>
    internal abstract class SwitcherBaseDouble : GH_Component
    {
        protected SwitcherBaseDouble(string name, string nickname, string description)
            : base(name, nickname, description, "Karamba", "Test")
        {
        }

        internal bool ExecuteParallel;

        internal List<string> Units { get; } = new List<string>();

        public override bool Write(GH_IWriter writer)
        {
            try
            {
                base.Write(writer);
            }
            catch
            {
                // The SDK base items need a live document server off-Rhino;
                // the double only mirrors the custom archive contract.
            }

            writer.SetBoolean("ExecuteParallel", this.ExecuteParallel);
            writer.SetBoolean("Hidden", true); // standard surface — filtered by the handler

            var units = writer.CreateChunk("EvalUnits");
            units.SetInt32("count", this.Units.Count);
            for (var i = 0; i < this.Units.Count; i++)
            {
                var unit = units.CreateChunk("unit", i);
                unit.SetString("name", this.Units[i]);
            }

            return true;
        }

        public override bool Read(GH_IReader reader)
        {
            try
            {
                base.Read(reader);
            }
            catch
            {
                // See Write: the double only mirrors the custom contract.
            }

            if (reader.ItemExists("ExecuteParallel"))
            {
                this.ExecuteParallel = reader.GetBoolean("ExecuteParallel");
            }

            var units = reader.FindChunk("EvalUnits");
            if (units != null)
            {
                this.Units.Clear();
                foreach (var unit in units.Chunks)
                {
                    foreach (var item in unit.Items)
                    {
                        if (item.Name == "name")
                        {
                            this.Units.Add(item._string);
                        }
                    }
                }
            }

            return true;
        }
    }
}

namespace Ironbug.Grasshopper.Component
{
    using System.Collections;

    /// <summary>
    /// Stand-in for <c>Ironbug.Grasshopper.Component.Ironbug_Component</c> —
    /// the shared base whose <c>Write()</c> persists <c>InstanceVersion</c>
    /// and <c>IconDisplayMode</c>. The full name is the dispatch contract:
    /// <c>IronbugHandler</c> matches it in the base-type chain because the
    /// plugin is not a compile-time reference.
    /// </summary>
    internal abstract class Ironbug_Component : GH_Component
    {
        protected Ironbug_Component(string name, string nickname)
            : base(name, nickname, "stand-in Ironbug component", "Ironbug", "Test")
        {
        }

        internal string InstanceVersion = "1.22.0.0";

        public override bool Write(GH_IWriter writer)
        {
            try
            {
                base.Write(writer);
            }
            catch
            {
                // The SDK base items need a live document server off-Rhino;
                // the double only mirrors the custom archive contract.
            }

            writer.SetString("InstanceVersion", this.InstanceVersion);
            writer.SetInt32("IconDisplayMode", 1);
            writer.SetBoolean("Hidden", true); // standard surface — filtered by the handler
            return true;
        }

        public override bool Read(GH_IReader reader)
        {
            // Intentionally not calling base.Read: GH_Component.Read →
            // GH_ComponentParamServer.ReadAllParameterData resolves param type
            // GUIDs through Instances.ComponentServer, which blocks without the
            // GH app (not an exception — a hang, uncatchable). Seeded replay
            // archives carry the real ParameterData written by Write() above,
            // so the param count is > 0 and the lookup actually runs.
            if (reader.ItemExists("InstanceVersion"))
            {
                this.InstanceVersion = reader.GetString("InstanceVersion");
            }

            return true;
        }
    }

    /// <summary>
    /// Stand-in for an <c>Ironbug_HVACComponent</c> descendant — the
    /// <c>_dupNum</c> archive flag whose <c>Read()</c> calls
    /// <c>AddDupParam()</c> to re-register the <c>DuplicateNumber_</c> input.
    /// </summary>
    internal sealed class Ironbug_HVACComponentDouble : Ironbug_Component
    {
        internal Ironbug_HVACComponentDouble()
            : base("IB_Fan", "Fan")
        {
        }

        internal bool DuplicateParamAdded;

        public override Guid ComponentGuid => new Guid("c01b9512-0000-4000-8000-0000000000f1");

        protected override void RegisterInputParams(GH_InputParamManager pManager)
        {
        }

        protected override void RegisterOutputParams(GH_OutputParamManager pManager)
        {
        }

        protected override void SolveInstance(IGH_DataAccess da)
        {
        }

        public override bool Read(GH_IReader reader)
        {
            base.Read(reader);
            if (reader.ItemExists("_dupNum") && reader.GetBoolean("_dupNum"))
            {
                this.AddDupParam();
            }

            return true;
        }

        /// <summary>Mirrors the private <c>AddDupParam()</c> re-registration.</summary>
        private void AddDupParam()
        {
            this.DuplicateParamAdded = true;
            var param = new Param_Integer
            {
                Name = "DuplicateNumber_",
                NickName = "dupN_",
                Optional = true,
                Access = GH_ParamAccess.item,
            };
            this.Params.RegisterInputParam(param);
        }
    }

    /// <summary>
    /// Stand-in for <c>Ironbug_SaveOSModel</c> — persists the
    /// <c>OverrideMode</c>/<c>_writeMode</c> save-mode items.
    /// </summary>
    internal sealed class Ironbug_SaveOSModelDouble : Ironbug_Component
    {
        internal Ironbug_SaveOSModelDouble()
            : base("IB_SaveOSModel", "SaveOSM")
        {
        }

        internal bool OverrideMode;

        internal int WriteMode;

        public override Guid ComponentGuid => new Guid("c01b9512-0000-4000-8000-0000000000f2");

        protected override void RegisterInputParams(GH_InputParamManager pManager)
        {
        }

        protected override void RegisterOutputParams(GH_OutputParamManager pManager)
        {
        }

        protected override void SolveInstance(IGH_DataAccess da)
        {
        }

        public override bool Read(GH_IReader reader)
        {
            base.Read(reader);
            if (reader.ItemExists("OverrideMode"))
            {
                this.OverrideMode = reader.GetBoolean("OverrideMode");
            }

            if (reader.ItemExists("_writeMode"))
            {
                this.WriteMode = reader.GetInt32("_writeMode");
            }

            return true;
        }
    }

    /// <summary>
    /// Stand-in for <c>Ironbug.Grasshopper.Component.Ironbug_ObjParams</c> —
    /// mirrors the private <c>FieldSet</c> property (rebuilt by
    /// <c>Read()</c> from <c>DataFieldSetType</c>), the private
    /// <c>AddFieldToParam(IB_Field)</c> input-registration API, and the dead
    /// variable-parameter contract (<c>CanInsertParameter</c> false,
    /// <c>CreateParameter</c> throws). The full name is the
    /// <c>OwnsParameterShape</c> contract.
    /// </summary>
    internal sealed class Ironbug_ObjParams : Ironbug_Component, IGH_VariableParameterComponent
    {
        /// <summary>Stand-in for <c>IB_Field</c> — name members only.</summary>
        internal sealed class FakeField
        {
            internal FakeField(string fullName)
            {
                this.FullName = fullName;
                this.FULLNAME = fullName.ToUpperInvariant();
            }

            public string FullName { get; }

            public string FULLNAME { get; }
        }

        internal Ironbug_ObjParams()
            : base("IB_ObjParams", "ObjParams")
        {
        }

        internal string FieldSetTypeName;

        internal bool AddFieldToParamCalled;

        /// <summary>Mirrors the private <c>FieldSet</c> property.</summary>
        private IEnumerable FieldSet { get; set; }

        public override Guid ComponentGuid => new Guid("c01b9512-5d83-4f5c-9116-ce897b94b2f2");

        protected override void RegisterInputParams(GH_InputParamManager pManager)
        {
        }

        protected override void RegisterOutputParams(GH_OutputParamManager pManager)
        {
            pManager.AddGenericParameter("HVACObjParams", "P", "HVACObjParams", GH_ParamAccess.item);
        }

        protected override void SolveInstance(IGH_DataAccess da)
        {
        }

        public override bool Write(GH_IWriter writer)
        {
            base.Write(writer);
            if (this.FieldSetTypeName != null)
            {
                writer.SetString("DataFieldSetType", this.FieldSetTypeName);
            }

            return true;
        }

        public override bool Read(GH_IReader reader)
        {
            base.Read(reader);
            if (reader.ItemExists("DataFieldSetType"))
            {
                this.FieldSetTypeName = reader.GetString("DataFieldSetType");

                // Mirrors Read() → GetFieldSet(type): the field list is
                // re-established from the persisted type name.
                this.FieldSet = new List<FakeField>
                {
                    new FakeField("Fan Efficiency"),
                    new FakeField("Pressure Rise"),
                    new FakeField("Motor Efficiency"),
                };
            }

            return true;
        }

        /// <summary>
        /// Mirrors the private <c>AddFieldToParam(IB_Field)</c>: registers a
        /// typed input named after the field, skipping names already present.
        /// </summary>
        private void AddFieldToParam(FakeField field)
        {
            this.AddFieldToParamCalled = true;
            if (this.Params.Input.Any(p => p.Name == field.FullName))
            {
                return;
            }

            var param = new Param_GenericObject
            {
                Name = field.FullName,
                NickName = field.FullName,
                Optional = true,
                Access = GH_ParamAccess.item,
            };
            var names = this.Params.Input.Select(p => p.Name).ToList();
            names.Add(field.FullName);
            names.Sort();
            this.Params.RegisterInputParam(param, names.IndexOf(field.FullName));
        }

        // Dead variable-parameter contract — mirrors the real component.

        /// <inheritdoc/>
        public bool CanInsertParameter(GH_ParameterSide side, int index) => false;

        /// <inheritdoc/>
        public bool CanRemoveParameter(GH_ParameterSide side, int index) => side == GH_ParameterSide.Input;

        /// <inheritdoc/>
        public IGH_Param CreateParameter(GH_ParameterSide side, int index) => throw new NotImplementedException();

        /// <inheritdoc/>
        public bool DestroyParameter(GH_ParameterSide side, int index) => true;

        /// <inheritdoc/>
        public void VariableParameterMaintenance()
        {
        }
    }

    /// <summary>
    /// Stand-in for <c>Ironbug.Grasshopper.Component.Ironbug_OutputParams</c> —
    /// mirrors the <c>_outputFrequency</c> archive item, the private
    /// <c>AddVariableToParam(string)</c> input-registration API, and the dead
    /// variable-parameter contract (<c>CanInsertParameter</c> false,
    /// <c>CreateParameter</c> returns null).
    /// </summary>
    internal sealed class Ironbug_OutputParams : Ironbug_Component, IGH_VariableParameterComponent
    {
        internal Ironbug_OutputParams()
            : base("IB_OutputParams", "OutputParams")
        {
        }

        internal int OutputFrequency;

        public override Guid ComponentGuid => new Guid("03687964-1876-4593-b038-23905c85d5cc");

        protected override void RegisterInputParams(GH_InputParamManager pManager)
        {
        }

        protected override void RegisterOutputParams(GH_OutputParamManager pManager)
        {
            pManager.AddGenericParameter("OutputVariables", "vars", "output variables", GH_ParamAccess.item);
        }

        protected override void SolveInstance(IGH_DataAccess da)
        {
        }

        public override bool Write(GH_IWriter writer)
        {
            base.Write(writer);
            writer.SetInt32("_outputFrequency", this.OutputFrequency);
            return true;
        }

        public override bool Read(GH_IReader reader)
        {
            base.Read(reader);
            if (reader.ItemExists("_outputFrequency"))
            {
                this.OutputFrequency = reader.GetInt32("_outputFrequency");
            }

            return true;
        }

        /// <summary>
        /// Mirrors the private <c>AddVariableToParam(string)</c>: registers a
        /// generic input named after the EnergyPlus output variable at the
        /// sorted position, skipping names already present.
        /// </summary>
        private void AddVariableToParam(string outputV)
        {
            if (this.Params.Input.Any(p => p.Name == outputV))
            {
                return;
            }

            var param = new Param_GenericObject
            {
                Name = outputV,
                NickName = outputV,
                Optional = true,
                Access = GH_ParamAccess.item,
            };
            var names = this.Params.Input.Select(p => p.Name).ToList();
            names.Add(outputV);
            names.Sort();
            this.Params.RegisterInputParam(param, names.IndexOf(outputV));
        }

        // Dead variable-parameter contract — mirrors the real component.

        /// <inheritdoc/>
        public bool CanInsertParameter(GH_ParameterSide side, int index) => false;

        /// <inheritdoc/>
        public bool CanRemoveParameter(GH_ParameterSide side, int index) => side != GH_ParameterSide.Output;

        /// <inheritdoc/>
        public IGH_Param CreateParameter(GH_ParameterSide side, int index) => null!;

        /// <inheritdoc/>
        public bool DestroyParameter(GH_ParameterSide side, int index) => true;

        /// <inheritdoc/>
        public void VariableParameterMaintenance()
        {
        }
    }
}

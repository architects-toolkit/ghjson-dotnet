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
using System.Runtime.CompilerServices;
using GhJSON.Core;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Serialization;
using GhJSON.Grasshopper.Serialization.ObjectHandlers;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Newtonsoft.Json.Linq;
using Xunit;

namespace GhJSON.Grasshopper.Tests.Serialization
{
    /// <summary>
    /// Verifies the optimizer-plugin handlers — Gene Pool (<c>gh.genepool</c>),
    /// Galapagos (<c>gh.galapagos</c>) and Octopus (<c>octopus.solver</c>) — on
    /// stand-in types that mirror the verified reflection surfaces of
    /// <c>GalapagosComponents.gha</c>/<c>Galapagos.dll</c>/<c>Octopus.gha</c>,
    /// which are not compile-time references. Also covers the late-bound
    /// <c>Gh_FitnessLandscape</c> generic-state contract. Uses standalone SDK
    /// objects only — no Rhino runtime activation.
    /// </summary>
    public class OptimizerHandlerTests
    {
        // ─────────────────────────── Gene Pool ───────────────────────────

        /// <summary>
        /// Stand-in for <c>GalapagosComponents.GalapagosGeneListObject</c>:
        /// same verified member surface (raw decimal bounds, clamped int
        /// count/decimals, private <c>m_values</c>). The indexer is named
        /// <c>Value</c> like the real <c>[IndexerName("Value")]</c> — the IL
        /// accessors are <c>get_Value</c>/<c>set_Value</c>, so a handler that
        /// requires <c>set_Item</c> must fail closed here exactly as it would
        /// against the real component. The setter pads with the midpoint, like
        /// the real <c>FixValueList</c>.
        /// </summary>
        private sealed class GenePoolDouble : GH_GeometryPipeline
        {
#pragma warning disable SA1401 // Fields should be private — mirrors the real layout
            private readonly List<decimal> m_values = new List<decimal>();
#pragma warning restore SA1401
            private int m_count;
            private int m_decimals;

            public override Guid ComponentGuid => GenePoolHandler.GenePoolGuid;

            public decimal Minimum { get; set; }

            public decimal Maximum { get; set; } = 100m;

            public int Count
            {
                get => this.m_count;
                set => this.m_count = Math.Max(0, value);
            }

            public int Decimals
            {
                get => this.m_decimals;
                set => this.m_decimals = Math.Min(12, Math.Max(0, value));
            }

            [IndexerName("Value")]
            public decimal this[int i]
            {
                get => i < this.m_values.Count ? this.m_values[i] : 0.5m * (this.Minimum + this.Maximum);
                set
                {
                    while (this.m_values.Count <= i)
                    {
                        this.m_values.Add(0.5m * (this.Minimum + this.Maximum));
                    }

                    this.m_values[i] = value;
                }
            }

            /// <summary>Reads the raw stored list (test backdoor for m_values).</summary>
            internal IReadOnlyList<decimal> StoredValues => this.m_values;
        }

        [Fact]
        public void GenePool_StandInMirrorsVerifiedSurface_NoSetItem()
        {
            // The real GalapagosGeneListObject indexer is [IndexerName("Value")],
            // so its IL accessors are get_Value/set_Value — a handler that still
            // requires set_Item must fail closed, which this stand-in proves by
            // construction.
            var flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
            Assert.Null(typeof(GenePoolDouble).GetMethod("set_Item", flags));
            Assert.NotNull(typeof(GenePoolDouble).GetMethod("set_Value", flags));
            Assert.NotNull(GenePoolHandler.ResolveSurface(new GenePoolDouble()));
        }

        [Fact]
        public void GenePool_CapturesStateWithMidpointPadding()
        {
            var source = new GenePoolDouble { Minimum = -10m, Maximum = 10m, Count = 4, Decimals = 2 };
            source[0] = 1.5m;
            source[2] = 99m; // out of range — capture clamps like the native writer

            var handler = new GenePoolHandler();
            var component = new GhJsonComponent { Name = "Gene Pool" };
            handler.Serialize(source, component);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions![GenePoolHandler_ExtensionKey]);
            Assert.Equal(4, payload["count"]!.Value<int>());
            Assert.Equal(2, payload["decimals"]!.Value<int>());
            Assert.Equal(-10.0, payload["minimum"]!.Value<double>());
            Assert.Equal(10.0, payload["maximum"]!.Value<double>());
            var values = Assert.IsType<JArray>(payload["values"]);
            Assert.Equal(4, values.Count);
            Assert.Equal(1.5, values[0]!.Value<double>());
            Assert.Equal(0.0, values[1]!.Value<double>());  // midpoint pad
            Assert.Equal(10.0, values[2]!.Value<double>()); // clamped to max
            Assert.Equal(0.0, values[3]!.Value<double>());
        }

        [Fact]
        public void GenePool_ParsedDocumentRoundTrip_RestoresState()
        {
            var source = new GenePoolDouble { Minimum = -5m, Maximum = 5m, Count = 3, Decimals = 1 };
            source[0] = -3.25m;
            source[1] = 0m;
            source[2] = 4m;

            var handler = new GenePoolHandler();
            var component = new GhJsonComponent { Name = "Gene Pool" };
            handler.Serialize(source, component);
            var parsed = RoundTrip(component);

            var target = new GenePoolDouble();
            handler.Deserialize(parsed, target);

            Assert.Equal(-5m, target.Minimum);
            Assert.Equal(5m, target.Maximum);
            Assert.Equal(3, target.Count);
            Assert.Equal(1, target.Decimals);
            Assert.Equal(3, target.StoredValues.Count);
            Assert.Equal(-3.25m, target.StoredValues[0]);
            Assert.Equal(0m, target.StoredValues[1]);
            Assert.Equal(4m, target.StoredValues[2]);
        }

        [Fact]
        public void GenePool_OutOfRangeValues_ClampLikeNative()
        {
            var handler = new GenePoolHandler();
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "Gene Pool",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [GenePoolHandler_ExtensionKey] = new JObject
                        {
                            ["count"] = 2,
                            ["decimals"] = 0,
                            ["minimum"] = 0.0,
                            ["maximum"] = 10.0,
                            ["values"] = new JArray(-20.0, 42.0),
                        },
                    },
                },
            });

            var target = new GenePoolDouble();
            handler.Deserialize(component, target);

            Assert.Equal(0m, target.StoredValues[0]);
            Assert.Equal(10m, target.StoredValues[1]);
        }

        [Fact]
        public void GenePool_MalformedPayload_LeavesStateUntouched()
        {
            var handler = new GenePoolHandler();
            var component = new GhJsonComponent
            {
                Name = "Gene Pool",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [GenePoolHandler_ExtensionKey] = new JObject
                        {
                            ["count"] = -3,
                            ["decimals"] = 0,
                            ["minimum"] = 0.0,
                            ["maximum"] = 10.0,
                            ["values"] = new JArray(),
                        },
                    },
                },
            };

            var target = new GenePoolDouble { Minimum = 1m, Maximum = 9m, Count = 2, Decimals = 5 };
            handler.Deserialize(component, target);

            Assert.Equal(1m, target.Minimum);
            Assert.Equal(9m, target.Maximum);
            Assert.Equal(2, target.Count);
            Assert.Equal(5, target.Decimals);
            Assert.Empty(target.StoredValues);
        }

        [Fact]
        public void GenePool_DecimalPrecision_StringFallbackSurvivesRoundTrip()
        {
            // 1.0000000000000001 does not round-trip through a double — the
            // handler must emit an invariant string so the exact decimal lands.
            var source = new GenePoolDouble { Minimum = 0m, Maximum = 10m, Count = 1 };
            source[0] = 1.0000000000000001m;

            var handler = new GenePoolHandler();
            var component = new GhJsonComponent { Name = "Gene Pool" };
            handler.Serialize(source, component);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions![GenePoolHandler_ExtensionKey]);
            Assert.Equal(JTokenType.String, ((JArray)payload["values"]!)[0]!.Type);

            var target = new GenePoolDouble();
            handler.Deserialize(RoundTrip(component), target);
            Assert.Equal(1.0000000000000001m, target.StoredValues[0]);
        }

        // ─────────────────────────── Galapagos solver ───────────────────────────

        private enum FakeSolverType
        {
            None = 0, GA = 1, SA = 2, LS = 3,
        }

        private enum FakeCouplingAlgorithm
        {
            isotropic = 1, exclusive = 2, biased = 3,
        }

        private enum FakeCoalescenceAlgorithm
        {
            crossover = 1, interpolate = 2, preference = 3,
        }

        private enum FakeMutationAlgorithm
        {
            point = 1, deletion = 2, amplification = 3, reversal = 4,
        }

        private sealed class FakeCoupling
        {
            public FakeCoupling()
            {
            }

            public FakeCoupling(FakeCouplingAlgorithm algorithm, int bias, int inclusionFactor)
            {
                this.Algorithm = algorithm;
                this.Bias = bias;
                this.InclusionFactor = inclusionFactor;
            }

            public FakeCouplingAlgorithm Algorithm { get; set; }

            public int Bias { get; set; }

            public int InclusionFactor { get; set; }
        }

        private sealed class FakeCoalescence
        {
            public FakeCoalescence()
            {
            }

            public FakeCoalescence(FakeCoalescenceAlgorithm algorithm, int preferenceFactor)
            {
                this.Algorithm = algorithm;
                this.PreferenceFactor = preferenceFactor;
            }

            public FakeCoalescenceAlgorithm Algorithm { get; set; }

            public int PreferenceFactor { get; set; }
        }

        private sealed class FakeMutation
        {
            public FakeMutation()
            {
            }

            public FakeMutation(FakeMutationAlgorithm algorithm, int frequency, int pointRange)
            {
                this.Algorithm = algorithm;
                this.Frequency = frequency;
                this.PointRange = pointRange;
            }

            public FakeMutationAlgorithm Algorithm { get; set; }

            public int Frequency { get; set; }

            public int PointRange { get; set; }
        }

        /// <summary>
        /// Stand-in for <c>Galapagos.Solvers.GP_SolverSettings</c>: same member
        /// names/types plus a trivial <c>Serialize</c>/<c>Deserialize</c> pair so
        /// the handler's echo verification path runs.
        /// </summary>
        private sealed class FakeSolverSettings
        {
            public FakeSolverType Solver { get; set; } = FakeSolverType.GA;

            public double Target { get; set; } = double.PositiveInfinity;

            public double Threshold { get; set; } = double.NaN;

            public int GA_InitialSize { get; set; } = 50;

            public int GA_MinimumSize { get; set; } = 20;

            public int GA_InitialBoost { get; set; } = 2;

            public int GA_FruitlessLimit { get; set; } = 50;

            public int GA_InbreedingFactor { get; set; } = 75;

            public int GA_MaintainPercentage { get; set; } = 5;

            public int SA_InitialEnergy { get; set; } = 100;

            public double SA_EnergyDecay { get; set; } = 0.95;

            public int SA_DriftRate { get; set; } = 25;

            public List<FakeCoupling> GA_Coupling { get; } = new List<FakeCoupling>
            {
                new FakeCoupling(FakeCouplingAlgorithm.biased, 2, 10),
                new FakeCoupling(FakeCouplingAlgorithm.biased, 5, 10),
                new FakeCoupling(FakeCouplingAlgorithm.isotropic, 1, 0),
            };

            public List<FakeCoalescence> GA_Coalescence { get; } = new List<FakeCoalescence>
            {
                new FakeCoalescence(FakeCoalescenceAlgorithm.preference, 80),
                new FakeCoalescence(FakeCoalescenceAlgorithm.interpolate, 50),
                new FakeCoalescence(FakeCoalescenceAlgorithm.crossover, 50),
            };

            public List<FakeMutation> GA_Mutations { get; } = new List<FakeMutation>
            {
                new FakeMutation(FakeMutationAlgorithm.point, 5, 1),
                new FakeMutation(FakeMutationAlgorithm.point, 15, 10),
                new FakeMutation(FakeMutationAlgorithm.point, 30, 25),
                new FakeMutation(FakeMutationAlgorithm.point, 60, 100),
            };

            public string Serialize()
            {
                return "<fake-settings/>";
            }

            public bool Deserialize(string data)
            {
                return data != null;
            }
        }

        /// <summary>
        /// Stand-in for <c>GalapagosComponents.GalapagosObject</c>: link lists +
        /// rw Settings/Output surface.
        /// </summary>
        private sealed class GalapagosDouble : GH_GeometryPipeline
        {
            public override Guid ComponentGuid => GalapagosHandler.GalapagosGuid;

            public List<Guid> Inputs { get; } = new List<Guid>();

            public Guid Output { get; set; }

            public FakeSolverSettings? Settings { get; set; }
        }

        [Fact]
        public void Galapagos_CapturesLinksAndSettings()
        {
            var genome = new GenePoolDouble { Count = 2 };
            var fitness = new GenePoolDouble { Count = 1 };
            var source = new GalapagosDouble { Settings = new FakeSolverSettings() };
            source.Inputs.Add(genome.InstanceGuid);
            source.Output = fitness.InstanceGuid;

            var handler = new GalapagosHandler();
            var component = new GhJsonComponent { Name = "Galapagos" };
            handler.Serialize(source, component);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions![GalapagosHandler_ExtensionKey]);
            Assert.Equal(genome.InstanceGuid.ToString(), ((JArray)payload["genomes"]!)[0]!.Value<string>());
            Assert.Equal(fitness.InstanceGuid.ToString(), payload["fitness"]!.Value<string>());

            var settings = Assert.IsType<JObject>(payload["settings"]);
            Assert.Equal("GA", settings["solver"]!.Value<string>());
            Assert.Equal("Infinity", settings["target"]!.Value<string>());
            Assert.Equal("NaN", settings["threshold"]!.Value<string>());
            Assert.Equal(50, settings["gaInitialSize"]!.Value<int>());
            Assert.Equal(3, ((JArray)settings["gaCoupling"]!).Count);
            Assert.Equal("biased", ((JArray)settings["gaCoupling"]!)[0]!["algorithm"]!.Value<string>());
            Assert.Equal(4, ((JArray)settings["gaMutations"]!).Count);
            Assert.Equal(0.95, settings["saEnergyDecay"]!.Value<double>());
        }

        [Fact]
        public void Galapagos_LinkGuidsConvertToIds()
        {
            var genome = new GenePoolDouble();
            var fitness = new GenePoolDouble();
            var source = new GalapagosDouble();
            source.Inputs.Add(genome.InstanceGuid);
            source.Inputs.Add(Guid.NewGuid()); // not captured — dropped
            source.Output = fitness.InstanceGuid;

            var handler = new GalapagosHandler();
            var component = new GhJsonComponent { Name = "Galapagos", Id = 1 };
            handler.Serialize(source, component);

            var guidToId = new Dictionary<Guid, int>
            {
                [genome.InstanceGuid] = 5,
                [fitness.InstanceGuid] = 9,
            };
            handler.ConvertLinkGuidsToIds(component, guidToId);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions![GalapagosHandler_ExtensionKey]);
            Assert.Equal(new[] { 5 }, ((JArray)payload["genomes"]!).Select(t => t.Value<int>()).ToArray());
            Assert.Equal(9, payload["fitness"]!.Value<int>());
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings!, w => w.Contains("outside the captured set"));
        }

        [Fact]
        public void Galapagos_ApplyDocumentLinks_ResolvesObjects()
        {
            var genome = new GenePoolDouble();
            var fitness = new GenePoolDouble();
            var target = new GalapagosDouble();
            var idToObject = new Dictionary<int, IGH_DocumentObject>
            {
                [5] = genome,
                [9] = fitness,
            };

            var component = new GhJsonComponent
            {
                Name = "Galapagos",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [GalapagosHandler_ExtensionKey] = new JObject
                        {
                            ["genomes"] = new JArray(5),
                            ["fitness"] = 9,
                        },
                    },
                },
            };

            var handler = new GalapagosHandler();
            handler.ApplyDocumentLinks(component, target, idToObject);

            Assert.Equal(new[] { genome.InstanceGuid }, target.Inputs.ToArray());
            Assert.Equal(fitness.InstanceGuid, target.Output);
        }

        [Fact]
        public void Galapagos_ParsedDocumentRoundTrip_RestoresSettings()
        {
            var source = new GalapagosDouble
            {
                Settings = new FakeSolverSettings
                {
                    Solver = FakeSolverType.SA,
                    Target = 0.001,
                    Threshold = 0.5,
                    SA_InitialEnergy = 200,
                    SA_EnergyDecay = 0.5,
                    SA_DriftRate = 10,
                    GA_InitialSize = 80,
                    GA_Coupling = { new FakeCoupling(FakeCouplingAlgorithm.exclusive, 7, 20) },
                },
            };

            var handler = new GalapagosHandler();
            var component = new GhJsonComponent { Name = "Galapagos" };
            handler.Serialize(source, component);
            var parsed = RoundTrip(component);

            var target = new GalapagosDouble { Settings = new FakeSolverSettings() };
            handler.Deserialize(parsed, target);

            var restored = Assert.IsType<FakeSolverSettings>(target.Settings);
            Assert.Equal(FakeSolverType.SA, restored.Solver);
            Assert.Equal(0.001, restored.Target);
            Assert.Equal(0.5, restored.Threshold);
            Assert.Equal(200, restored.SA_InitialEnergy);
            Assert.Equal(0.5, restored.SA_EnergyDecay);
            Assert.Equal(10, restored.SA_DriftRate);
            Assert.Equal(80, restored.GA_InitialSize);
            Assert.Equal(4, restored.GA_Coupling.Count); // 3 defaults + appended entry
            Assert.Equal(FakeCouplingAlgorithm.exclusive, restored.GA_Coupling[3].Algorithm);
            Assert.Equal(7, restored.GA_Coupling[3].Bias);
            Assert.Equal(20, restored.GA_Coupling[3].InclusionFactor);
        }

        [Fact]
        public void Galapagos_InvalidSettings_LeaveTargetUntouched()
        {
            var component = RoundTrip(new GhJsonComponent
            {
                Name = "Galapagos",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [GalapagosHandler_ExtensionKey] = new JObject
                        {
                            ["settings"] = new JObject
                            {
                                ["solver"] = "not-a-solver",
                            },
                        },
                    },
                },
            });

            var original = new FakeSolverSettings { GA_InitialSize = 42 };
            var target = new GalapagosDouble { Settings = original };
            new GalapagosHandler().Deserialize(component, target);

            Assert.Same(original, target.Settings);
            Assert.Equal(42, target.Settings.GA_InitialSize);
        }

        // ─────────────────────────── Octopus solver ───────────────────────────

        private enum FakeObjectiveType
        {
            GH = 0, GeneticSimilarity = 1, GeneticDiversity = 2,
        }

        /// <summary>
        /// Stand-in for the Octopus <c>GA</c> object: parameterless ctor,
        /// <c>owner_</c> field, Inputs/Outputs wrapper lists, and every
        /// whitelisted scalar member with the exact verified name/type.
        /// </summary>
        private sealed class FakeGa
        {
#pragma warning disable SA1401, CS0649, CS8618, CS8601, CS8604 // mirrors the real field surface
            public OctopusDouble? owner_;

            public List<FakeGeneWrapper> Inputs = new List<FakeGeneWrapper>();

            public List<FakeObjectiveWrapper> Outputs = new List<FakeObjectiveWrapper>();

            // whitelisted scalar members — same names/types as the real GA
            public int GAtype;
            public int HypeMatingType;
            public double bound;
            public int nrOfSamples;
            public int MutationType;
            public double MutationRate;
            public double MutationProbability;
            public double Elitism;
            public double CrossoverRate;
            public double eta_mutation;
            public double eta_recombination;
            public double individual_mutation_probability;
            public double individual_recombination_probability;
            public double variable_mutation_probability;
            public double variable_recombination_probability;
            public double variable_swap_probability;
            public int use_symmetric_recombination;
            public int timeLimitPerSolution { get; set; }
            public int SensitivityFrom;
            public int SensitivityTo;
            public int recordHistoryInterval;
            public int writeHistoryInterval;
            public int NoOfHistorySolutions;
            public string historyDirectory;
            public int ExportFrom;
            public int ExportTo;
            public bool ExportFront;
            public bool ExportGeneration;
            public bool ExportNonFront;
            public bool ExportObjectives;
            public bool ExportParameters;
            public bool connectionCheck;
            public bool minimizeRhinoOnStart { get; set; }
            public bool runWithinNetwork { get; set; }
            public bool fillByRandomTries { get; set; }
            public bool DiversifyParameters { get; set; }
            public bool KeepExtremes { get; set; }
            public bool AutoAdaptR { get; set; }
            public bool DynamicSeeding { get; set; }
            public int fitnessType { get; set; }
            public int ProblemType { get; set; }
            public double UpdateInterval { get; set; }
            public int TournamentSize { get; set; }
            public int PopulationSize { get; set; }
            public int ArchiveSize { get; set; }
            public int Generations { get; set; }
            public bool BAfastTruncation { get; set; }
            public double WeightPrefered { get; set; }
            public bool SingleStepping { get; set; }
            public bool ModifyViewportBkgrd { get; set; }
            private double discrepancyFactor;
            private int m_archiveFromJustParetosWithTruncation;
            private int m_archiveFromParetosPlusFittestAdded;
#pragma warning restore SA1401, CS0649, CS8618, CS8601, CS8604

            /// <summary>Test backdoor for the private whitelisted members.</summary>
            internal (double Discrepancy, int Trunc, int Added) ReadPrivateSettings()
            {
                return (this.discrepancyFactor, this.m_archiveFromJustParetosWithTruncation, this.m_archiveFromParetosPlusFittestAdded);
            }

            /// <summary>Test hook: seeds the private whitelisted members.</summary>
            internal void WritePrivateSettings(double discrepancy, int trunc, int added)
            {
                this.discrepancyFactor = discrepancy;
                this.m_archiveFromJustParetosWithTruncation = trunc;
                this.m_archiveFromParetosPlusFittestAdded = added;
            }
        }

        /// <summary>Stand-in for <c>GHGA_ParameterWrapper</c> (8-arg ctor + rw props).</summary>
        private sealed class FakeGeneWrapper
        {
            public FakeGeneWrapper(int type, int poolIndex, object pO, Guid id, string name, double from, double to, double val)
            {
                this.ParamType = type;
                this.PoolIndex = poolIndex;
                this.ParamObject = pO;
                this.ID = id;
                this.Name = name;
                this.MinSlider = from;
                this.MinSliderSet = from;
                this.MaxSlider = to;
                this.MaxSliderSet = to;
                this.Value = val;
                this.Modify = true;
            }

            public int ParamType { get; set; }

            public int PoolIndex { get; set; }

            public object? ParamObject { get; }

            public Guid ID { get; set; }

            public string Name { get; set; }

            public bool Modify { get; set; }

            public double MinSlider { get; set; }

            public double MinSliderSet { get; set; }

            public double Value { get; set; }

            public double MaxSlider { get; set; }

            public double MaxSliderSet { get; set; }
        }

        /// <summary>
        /// Stand-in for <c>GHGA_NumParameters</c>: 4-arg ctor + auto-props +
        /// the private <c>m_*</c> backing fields the real setters side-effect.
        /// </summary>
        private sealed class FakeObjectiveWrapper
        {
#pragma warning disable SA1401, CS0169, CS0649, CS8618 // mirrors the real field layout
            private string m_givenName = string.Empty;
            private bool m_CheckMax;
            private double m_maxVal;
            private bool m_modify;
            private bool m_showOnAxe1;
            private bool m_showOnAxe2;
            private bool m_showOnAxe3;
            private bool m_showOnAxe4;
            private bool m_showOnAxe5;
#pragma warning restore SA1401, CS0169, CS0649, CS8618

            public FakeObjectiveWrapper(Guid id, string name, int listInd, FakeGa ga)
            {
                this.ID = id;
                this.Name = name;
                this.ListIndex = listInd;
                this.Ga = ga;
                this.objType = FakeObjectiveType.GH;
            }

            public FakeGa Ga { get; }

            public Guid ID { get; set; }

            public string Name { get; set; }

            public bool ForceDiversity { get; set; }

            public int ListIndex { get; set; }

            public string? CanvasName { get; set; }

            public FakeObjectiveType objType { get; set; }

            /// <summary>Test backdoor for the private backing fields.</summary>
            internal (string GivenName, bool CheckMax, double MaxVal, bool Modify, bool[] Axes) ReadFields()
            {
                return (
                    this.m_givenName,
                    this.m_CheckMax,
                    this.m_maxVal,
                    this.m_modify,
                    new[] { this.m_showOnAxe1, this.m_showOnAxe2, this.m_showOnAxe3, this.m_showOnAxe4, this.m_showOnAxe5 });
            }
        }

        /// <summary>Stand-in for <c>OctopusOriginalComponent</c>.</summary>
        private sealed class OctopusDouble : GH_GeometryPipeline
        {
#pragma warning disable SA1401 // mirrors the public ga field
            public FakeGa? ga;
#pragma warning restore SA1401

            public override Guid ComponentGuid => OctopusHandler.OctopusGuid;

            public List<Guid> Inputs { get; } = new List<Guid>();

            public List<Guid> Output { get; } = new List<Guid>();
        }

        [Fact]
        public void Octopus_CapturesLinksSettingsAndWrappers()
        {
            var genome = new GenePoolDouble();
            var objective = new GenePoolDouble();
            var source = new OctopusDouble
            {
                ga = new FakeGa
                {
                    PopulationSize = 64,
                    MutationRate = 0.3,
                    historyDirectory = "octopus-history",
                    DiversifyParameters = true,
                },
            };
            source.ga.WritePrivateSettings(0.25, 1, 0);
            source.Inputs.Add(genome.InstanceGuid);
            source.Output.Add(objective.InstanceGuid);
            source.ga.Inputs.Add(new FakeGeneWrapper(0, -1, genome, genome.InstanceGuid, "slider", 0, 100, 50));
            var wrapper = new FakeObjectiveWrapper(objective.InstanceGuid, "fitness", 0, source.ga);
            source.ga.Outputs.Add(wrapper);
            var pseudo = new FakeObjectiveWrapper(Guid.Empty, "diversity", 1, source.ga);
            source.ga.Outputs.Add(pseudo);

            var handler = new OctopusHandler();
            var component = new GhJsonComponent { Name = "Octopus" };
            handler.Serialize(source, component);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions![OctopusHandler_ExtensionKey]);
            Assert.Equal(genome.InstanceGuid.ToString(), ((JArray)payload["genomes"]!)[0]!.Value<string>());
            Assert.Equal(objective.InstanceGuid.ToString(), ((JArray)payload["objectives"]!)[0]!.Value<string>());

            var settings = Assert.IsType<JObject>(payload["settings"]);
            Assert.Equal(64, settings["populationSize"]!.Value<int>());
            Assert.Equal(0.3, settings["mutationRate"]!.Value<double>());
            Assert.Equal("octopus-history", settings["historyDirectory"]!.Value<string>());
            Assert.True(settings["diversifyParameters"]!.Value<bool>());
            Assert.Equal(0.25, settings["discrepancyFactor"]!.Value<double>());
            Assert.Equal(1, settings["archiveFromJustParetosWithTruncation"]!.Value<int>());

            var genomeSettings = Assert.IsType<JArray>(payload["genomeSettings"]);
            Assert.Single(genomeSettings);
            Assert.Equal(genome.InstanceGuid.ToString(), genomeSettings[0]!["id"]!.Value<string>());
            Assert.Equal(0, genomeSettings[0]!["paramType"]!.Value<int>());
            Assert.Equal(50.0, genomeSettings[0]!["value"]!.Value<double>());

            var objectiveSettings = Assert.IsType<JArray>(payload["objectiveSettings"]);
            Assert.Equal(2, objectiveSettings.Count);
            Assert.Equal("GH", objectiveSettings[0]!["objType"]!.Value<string>());
            Assert.Equal(JTokenType.Null, objectiveSettings[1]!["id"]!.Type);
        }

        [Fact]
        public void Octopus_ApplyDocumentLinks_BuildsGaAndLinks()
        {
            var genome = new GenePoolDouble();
            var objective = new GenePoolDouble();
            var idToObject = new Dictionary<int, IGH_DocumentObject>
            {
                [3] = genome,
                [7] = objective,
            };

            var component = RoundTrip(new GhJsonComponent
            {
                Name = "Octopus",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [OctopusHandler_ExtensionKey] = new JObject
                        {
                            ["genomes"] = new JArray(3),
                            ["objectives"] = new JArray(7),
                            ["settings"] = new JObject
                            {
                                ["populationSize"] = 42,
                                ["mutationRate"] = 0.15,
                                ["keepExtremes"] = true,
                                ["historyDirectory"] = "runs",
                            },
                            ["genomeSettings"] = new JArray(
                                new JObject
                                {
                                    ["id"] = 3,
                                    ["paramType"] = 1,
                                    ["poolIndex"] = 2,
                                    ["name"] = "pool",
                                    ["minSlider"] = -5.0,
                                    ["maxSlider"] = 5.0,
                                    ["value"] = 1.5,
                                    ["minSliderSet"] = -4.0,
                                    ["maxSliderSet"] = 4.0,
                                    ["modify"] = false,
                                }),
                            ["objectiveSettings"] = new JArray(
                                new JObject
                                {
                                    ["id"] = 7,
                                    ["objType"] = "GH",
                                    ["name"] = "fitness",
                                    ["givenName"] = "mass",
                                    ["listIndex"] = 0,
                                    ["canvasName"] = "Fit",
                                    ["checkMax"] = true,
                                    ["maxVal"] = 99.5,
                                    ["forceDiversity"] = true,
                                    ["modify"] = false,
                                    ["showOnAxes"] = new JArray(true, false, true, false, true),
                                },
                                new JObject
                                {
                                    ["id"] = JValue.CreateNull(),
                                    ["objType"] = "GeneticDiversity",
                                    ["name"] = "diversity",
                                    ["listIndex"] = 1,
                                }),
                        },
                    },
                },
            });

            var target = new OctopusDouble();
            new OctopusHandler().ApplyDocumentLinks(component, target, idToObject);

            Assert.Equal(new[] { genome.InstanceGuid }, target.Inputs.ToArray());
            Assert.Equal(new[] { objective.InstanceGuid }, target.Output.ToArray());

            var ga = Assert.IsType<FakeGa>(target.ga);
            Assert.Same(target, ga.owner_);
            Assert.Equal(42, ga.PopulationSize);
            Assert.Equal(0.15, ga.MutationRate);
            Assert.True(ga.KeepExtremes);
            Assert.Equal("runs", ga.historyDirectory);

            var genomeWrapper = Assert.Single(ga.Inputs);
            Assert.Equal(1, genomeWrapper.ParamType);
            Assert.Equal(2, genomeWrapper.PoolIndex);
            Assert.Same(genome, genomeWrapper.ParamObject);
            Assert.Equal(genome.InstanceGuid, genomeWrapper.ID);
            Assert.Equal(-5.0, genomeWrapper.MinSlider);
            Assert.Equal(5.0, genomeWrapper.MaxSlider);
            Assert.Equal(-4.0, genomeWrapper.MinSliderSet);
            Assert.Equal(4.0, genomeWrapper.MaxSliderSet);
            Assert.Equal(1.5, genomeWrapper.Value);
            Assert.False(genomeWrapper.Modify);

            Assert.Equal(2, ga.Outputs.Count);
            var objectiveWrapper = ga.Outputs[0];
            Assert.Equal(objective.InstanceGuid, objectiveWrapper.ID);
            var fields = objectiveWrapper.ReadFields();
            Assert.Equal("mass", fields.GivenName);
            Assert.True(fields.CheckMax);
            Assert.Equal(99.5, fields.MaxVal);
            Assert.False(fields.Modify);
            Assert.Equal(new[] { true, false, true, false, true }, fields.Axes);
            Assert.Equal(FakeObjectiveType.GH, objectiveWrapper.objType);
            Assert.True(objectiveWrapper.ForceDiversity);
            Assert.Equal("Fit", objectiveWrapper.CanvasName);

            var pseudo = ga.Outputs[1];
            Assert.Equal(Guid.Empty, pseudo.ID);
            Assert.Equal(FakeObjectiveType.GeneticDiversity, pseudo.objType);
        }

        [Fact]
        public void Octopus_LinksOnlyPayload_LeavesGaUntouched()
        {
            var genome = new GenePoolDouble();
            var existingGa = new FakeGa { PopulationSize = 77 };
            var target = new OctopusDouble { ga = existingGa };

            var component = new GhJsonComponent
            {
                Name = "Octopus",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [OctopusHandler_ExtensionKey] = new JObject
                        {
                            ["genomes"] = new JArray(4),
                        },
                    },
                },
            };

            new OctopusHandler().ApplyDocumentLinks(
                component,
                target,
                new Dictionary<int, IGH_DocumentObject> { [4] = genome });

            Assert.Same(existingGa, target.ga);
            Assert.Equal(77, target.ga!.PopulationSize);
            Assert.Equal(new[] { genome.InstanceGuid }, target.Inputs.ToArray());
        }

        [Fact]
        public void Octopus_MalformedGaState_ReportsAndSkips()
        {
            var component = new GhJsonComponent
            {
                Name = "Octopus",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        [OctopusHandler_ExtensionKey] = new JObject
                        {
                            ["settings"] = "not-an-object",
                        },
                    },
                },
            };

            var target = new OctopusDouble();
            var diagnostics = ObjectHandlerOrchestrator.ApplyDocumentLinks(
                component,
                target,
                new Dictionary<int, IGH_DocumentObject>());

            Assert.Null(target.ga);
            Assert.Contains(diagnostics, d => d.Code == "octopus.invalid-state");
        }

        [Fact]
        public void Octopus_ConvertLinkGuidsToIds_RewritesNestedIds()
        {
            var genome = new GenePoolDouble();
            var source = new OctopusDouble { ga = new FakeGa() };
            source.Inputs.Add(genome.InstanceGuid);
            source.ga.Inputs.Add(new FakeGeneWrapper(0, -1, genome, genome.InstanceGuid, "s", 0, 1, 0.5));

            var handler = new OctopusHandler();
            var component = new GhJsonComponent { Name = "Octopus", Id = 1 };
            handler.Serialize(source, component);
            handler.ConvertLinkGuidsToIds(
                component,
                new Dictionary<Guid, int> { [genome.InstanceGuid] = 12 });

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions![OctopusHandler_ExtensionKey]);
            Assert.Equal(12, ((JArray)payload["genomes"]!)[0]!.Value<int>());
            Assert.Equal(12, ((JArray)payload["genomeSettings"]!)[0]!["id"]!.Value<int>());
        }

        // ─────────────────────────── Fitness Landscape contract ───────────────────────────

        private enum FakeColourMode
        {
            None = 0, Elevation = 1, Basins = 2, Features = 3, Slope = 4, Direction = 5,
        }

        private enum FakeContourMode
        {
            None = 0, Few = 1, Some = 2, Many = 3,
        }

        /// <summary>
        /// Stand-in for <c>GalapagosComponents.GalapagosFitnessLandscape</c>:
        /// same three private fields the native <c>Write()</c> persists.
        /// </summary>
        private sealed class FitnessLandscapeDouble : GH_GeometryPipeline
        {
#pragma warning disable CS0649, CS0169
            private FakeColourMode _colourMode;
            private FakeContourMode _contourMode;
            private bool _RemapLandscape;
#pragma warning restore CS0649, CS0169

            internal (FakeColourMode Colour, FakeContourMode Contour, bool Remap) Read()
            {
                return (this._colourMode, this._contourMode, this._RemapLandscape);
            }

            internal void Write(FakeColourMode colour, FakeContourMode contour, bool remap)
            {
                this._colourMode = colour;
                this._contourMode = contour;
                this._RemapLandscape = remap;
            }
        }

        [Fact]
        public void FitnessLandscapeContract_BuildMembers_RequiresVerifiedShape()
        {
            Assert.Null(GenericStateMemberRegistry.BuildFitnessLandscapeMembers(typeof(GH_DialKnob)));

            var members = GenericStateMemberRegistry.BuildFitnessLandscapeMembers(typeof(FitnessLandscapeDouble));
            Assert.NotNull(members);
            Assert.Equal(
                new[] { "ColourMode", "ContourMode", "Remap" },
                members!.Select(m => m.Name).ToArray());
        }

        [Fact]
        public void FitnessLandscapeContract_ParsedDocumentRoundTrip_RestoresMembers()
        {
            var members = GenericStateMemberRegistry.BuildFitnessLandscapeMembers(typeof(FitnessLandscapeDouble));
            Assert.NotNull(members);
            GenericStateMemberRegistry.Register(typeof(FitnessLandscapeDouble), members!);

            var source = new FitnessLandscapeDouble();
            source.Write(FakeColourMode.Basins, FakeContourMode.Many, true);

            var handler = new GenericStateHandler();
            var component = new GhJsonComponent { Name = "Fitness Landscape" };
            handler.Serialize(source, component);

            var payload = Assert.IsType<JObject>(
                component.ComponentState!.Extensions!["gh.generic.state"]);
            var properties = Assert.IsType<JObject>(payload["properties"]);
            Assert.Equal("Basins", properties["ColourMode"]!.Value<string>());
            Assert.Equal("Many", properties["ContourMode"]!.Value<string>());
            Assert.True(properties["Remap"]!.Value<bool>());

            var target = new FitnessLandscapeDouble();
            handler.Deserialize(RoundTrip(component), target);

            var restored = target.Read();
            Assert.Equal(FakeColourMode.Basins, restored.Colour);
            Assert.Equal(FakeContourMode.Many, restored.Contour);
            Assert.True(restored.Remap);
        }

        // ─────────────────────────── helpers ───────────────────────────

        private const string GenePoolHandler_ExtensionKey = "gh.genepool";

        private const string GalapagosHandler_ExtensionKey = "gh.galapagos";

        private const string OctopusHandler_ExtensionKey = "octopus.solver";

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

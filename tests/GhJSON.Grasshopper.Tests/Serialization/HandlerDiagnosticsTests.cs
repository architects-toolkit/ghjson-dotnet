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
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Diagnostics;
using GhJSON.Grasshopper.Serialization;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Xunit;

namespace GhJSON.Grasshopper.Tests.Serialization
{
    /// <summary>
    /// Verifies the operation-boundary diagnostics contract: warnings and
    /// errors a handler appends during a pass become typed
    /// <see cref="GhJsonOperationDiagnostic"/> entries, handler exceptions are
    /// contained and reported, and diagnostics persisted on the source
    /// component are never replayed as new operation findings.
    /// </summary>
    public class HandlerDiagnosticsTests
    {
        private const string ProbeName = "GhJsonDiagnosticsProbe";

        private sealed class ProseHandler : IObjectHandler
        {
            public int Priority => 1000;
            public string? SchemaExtensionUrl => null;

            public bool CanHandle(IGH_DocumentObject obj) => obj?.Name == ProbeName;

            public bool CanHandle(GhJsonComponent component) => component?.Name == ProbeName;

            public void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
            {
            }

            public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
            {
                component.Warnings ??= new List<string>();
                component.Warnings.Add("probe handler warning");
                component.Errors ??= new List<string>();
                component.Errors.Add("probe handler error");
            }
        }

        private sealed class ThrowingHandler : IObjectHandler
        {
            public int Priority => 1000;
            public string? SchemaExtensionUrl => null;

            public bool CanHandle(IGH_DocumentObject obj) => obj?.Name == ProbeName;

            public bool CanHandle(GhJsonComponent component) => component?.Name == ProbeName;

            public void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
            {
            }

            public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
            {
                throw new InvalidOperationException("probe handler blew up");
            }
        }

        [Fact]
        public void Deserialize_HandlerProse_BecomesTypedDiagnostics()
        {
            var handler = new ProseHandler();
            ObjectHandlerRegistry.Register(handler);
            try
            {
                var component = new GhJsonComponent { Name = ProbeName };
                var diagnostics = ObjectHandlerOrchestrator.Deserialize(component, new GH_MultiDimensionalSlider());

                Assert.Contains(diagnostics, d =>
                    d.Code == "handler.warning" &&
                    d.Severity == GhJsonDiagnosticSeverity.Warning &&
                    d.Message == "probe handler warning");
                Assert.Contains(diagnostics, d =>
                    d.Code == "handler.error" &&
                    d.Severity == GhJsonDiagnosticSeverity.Error &&
                    d.Message == "probe handler error");

                // The prose channel still receives the entries for compatibility.
                Assert.Contains(component.Warnings!, w => w == "probe handler warning");
                Assert.Contains(component.Errors!, e => e == "probe handler error");
            }
            finally
            {
                ObjectHandlerRegistry.Unregister(handler);
            }
        }

        [Fact]
        public void Deserialize_PersistedProse_IsNotReplayed()
        {
            var handler = new ProseHandler();
            ObjectHandlerRegistry.Register(handler);
            try
            {
                var component = new GhJsonComponent
                {
                    Name = ProbeName,
                    Warnings = new List<string> { "persisted warning from the file" },
                    Errors = new List<string> { "persisted error from the file" },
                };

                var diagnostics = ObjectHandlerOrchestrator.Deserialize(component, new GH_MultiDimensionalSlider());

                Assert.DoesNotContain(diagnostics, d => d.Message.Contains("persisted"));
                Assert.Contains(diagnostics, d => d.Message == "probe handler warning");
            }
            finally
            {
                ObjectHandlerRegistry.Unregister(handler);
            }
        }

        [Fact]
        public void Deserialize_ThrowingHandler_BecomesErrorDiagnostic()
        {
            var handler = new ThrowingHandler();
            ObjectHandlerRegistry.Register(handler);
            try
            {
                var component = new GhJsonComponent { Name = ProbeName };
                var diagnostics = ObjectHandlerOrchestrator.Deserialize(component, new GH_MultiDimensionalSlider());

                Assert.Contains(diagnostics, d =>
                    d.Code == "handler.error" &&
                    d.Severity == GhJsonDiagnosticSeverity.Error &&
                    d.Message.Contains("probe handler blew up"));

                Assert.Contains(component.Errors!, e => e.Contains("ThrowingHandler"));
            }
            finally
            {
                ObjectHandlerRegistry.Unregister(handler);
            }
        }
    }
}

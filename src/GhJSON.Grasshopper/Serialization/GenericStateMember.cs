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
using Grasshopper.Kernel;

namespace GhJSON.Grasshopper.Serialization
{
    /// <summary>
    /// One explicitly registered serializable state member of a document object.
    /// Members are the only state <see cref="ObjectHandlers.GenericStateHandler"/>
    /// may read or write: there is no broad reflection over arbitrary public
    /// members, so JSON payloads cannot trigger setters that were never opted in.
    /// </summary>
    /// <param name="Name">The member key inside the <c>gh.generic.state</c> properties object.</param>
    /// <param name="ValueType">The CLR type of the member value, used for conversion on restore.</param>
    /// <param name="Read">Reads the member value from the live object.</param>
    /// <param name="Write">Writes a converted member value back onto the live object.</param>
    internal sealed record GenericStateMember(
        string Name,
        Type ValueType,
        Func<IGH_DocumentObject, object?> Read,
        Action<IGH_DocumentObject, object?> Write)
    {
        /// <summary>
        /// Creates a typed member bound to <typeparamref name="TObject"/>:
        /// the read/write delegates cast the document object once, so member
        /// code stays strongly typed while the registry stays object-agnostic.
        /// </summary>
        /// <typeparam name="TObject">The document object type the member applies to.</typeparam>
        /// <typeparam name="TValue">The member value type.</typeparam>
        /// <param name="name">The member key inside the properties object.</param>
        /// <param name="read">Reads the member value.</param>
        /// <param name="write">Writes the member value.</param>
        /// <returns>The registered member descriptor.</returns>
        internal static GenericStateMember Member<TObject, TValue>(
            string name,
            Func<TObject, TValue> read,
            Action<TObject, TValue> write)
            where TObject : class, IGH_DocumentObject
        {
            return new GenericStateMember(
                name,
                typeof(TValue),
                obj => read((TObject)obj),
                (obj, value) => write((TObject)obj, (TValue)value!));
        }
    }
}

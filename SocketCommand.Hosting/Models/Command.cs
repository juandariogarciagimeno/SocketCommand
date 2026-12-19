// --------------------------------------------------------------------------------------------------
// <copyright file="Command.cs" company="juandariogg">
// Licensed under the MIT license. See LICENSE file in the samples root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------

namespace SocketCommand.Hosting.Models;

using SocketCommand.Hosting.Core;
using System.Linq.Expressions;
using System.Reflection;

/// <summary>
/// Command model for Socket data.
/// </summary>
internal sealed class Command
{
    private Lazy<CompiledHandler>? compiledHandler;

    /// <summary>
    /// Gets or sets the name of the command.
    /// </summary>
    public string Name { get; init; } = null!;

    /// <summary>
    /// Gets or sets the delegate to handle the command.
    /// </summary>
    public Delegate Handler { get; init; } = null!;

    /// <summary>
    /// Gets or sets the caster for the handler type.
    /// </summary>
    public Func<object, object>? Caster { get; set; }

    /// <summary>
    /// Gets the handler parameter metadata.
    /// </summary>
    public ParameterInfo[] Parameters => Compiled.Value.Parameters;

    private Lazy<CompiledHandler> Compiled => compiledHandler ??= new Lazy<CompiledHandler>(Compile, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// Validates and compiles the delegate adapter before the host starts.
    /// </summary>
    public void Prepare()
    {
        _ = Compiled.Value;
    }

    /// <summary>
    /// Invokes the compiled handler adapter.
    /// </summary>
    public object? Invoke(object?[] arguments)
    {
        return Compiled.Value.Invoker(arguments);
    }

    private CompiledHandler Compile()
    {
        ArgumentNullException.ThrowIfNull(Handler);
        _ = SocketMessageHeader.Encode(Name, Guid.Empty);

        var methodParameters = Handler.Method.GetParameters();
        if (methodParameters.Any(parameter => parameter.ParameterType.IsByRef || parameter.ParameterType.IsPointer) ||
            Handler.Method.ReturnType.IsByRef || Handler.Method.ReturnType.IsPointer)
        {
            throw new ArgumentException("Command handlers cannot use by-reference or pointer parameters or return values.", nameof(Handler));
        }

        var arguments = Expression.Parameter(typeof(object[]), "arguments");
        var invocationArguments = methodParameters
            .Select((parameter, index) => Expression.Convert(Expression.ArrayIndex(arguments, Expression.Constant(index)), parameter.ParameterType))
            .ToArray();
        var invocation = Expression.Invoke(Expression.Constant(Handler), invocationArguments);
        Expression body = invocation.Type == typeof(void)
            ? Expression.Block(invocation, Expression.Constant(null, typeof(object)))
            : Expression.Convert(invocation, typeof(object));
        var invoker = Expression.Lambda<Func<object?[], object?>>(body, arguments).Compile();

        return new CompiledHandler(methodParameters, invoker);
    }

    private sealed class CompiledHandler
    {
        public CompiledHandler(ParameterInfo[] parameters, Func<object?[], object?> invoker)
        {
            Parameters = parameters;
            Invoker = invoker;
        }

        public ParameterInfo[] Parameters { get; }

        public Func<object?[], object?> Invoker { get; }
    }
}

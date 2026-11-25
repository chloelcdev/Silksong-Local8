using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;

namespace Local8.Silksong.Native;

internal struct RoutineErrors
{
	private Exception? first;

	private List<Exception>? errors;

	internal void Add(Exception error)
	{
		if (first == null)
		{
			first = error;
			return;
		}
		List<Exception> list = errors;
		if (list == null)
		{
			List<Exception> list2 = new List<Exception> { first };
			List<Exception> list3 = list2;
			errors = list2;
			list = list3;
		}
		list.Add(error);
	}

	internal Exception? Result(string message)
	{
		if (errors != null)
		{
			return new AggregateException(message, errors);
		}
		return first;
	}

	internal void Throw(string message)
	{
		Exception ex = Result(message);
		if (ex != null)
		{
			ExceptionDispatchInfo.Capture(ex).Throw();
		}
	}

	internal static Exception Join(string message, Exception? original, Exception cleanup)
	{
		if (original != null)
		{
			return new AggregateException(message, original, cleanup);
		}
		return cleanup;
	}
}

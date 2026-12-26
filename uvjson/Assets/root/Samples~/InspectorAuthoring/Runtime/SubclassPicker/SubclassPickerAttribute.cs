using UnityEngine;

namespace Saesentsessis.Json.Schema.Authoring
{
	/// <summary>
	/// Lets you pick the class of a <c>[SerializeReference]</c> field in the Inspector. On an array or a list, of each element.
	/// </summary>
	/// <remarks>
	/// Offers the classes that fit the field and that Unity can store in it: not abstract, not generic, marked
	/// <c>[Serializable]</c>, with a constructor without parameters, which can be private.
	/// </remarks>
	public sealed class SubclassPickerAttribute : PropertyAttribute
	{
	}
}

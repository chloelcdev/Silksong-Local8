using System;
using System.Collections.Generic;
using GlobalEnums;
using Local8.Silksong.Core;
using UnityEngine;

namespace Local8.Silksong.Native;

internal static class TravelMenuViews
{
	private static readonly FieldAccess.InstanceField<InventoryPaneStandalone, InventoryPaneInput> PaneInput = FieldAccess.Instance<InventoryPaneStandalone, InventoryPaneInput>("paneInput");

	internal static InventoryPaneStandalone? Pane(object map)
	{
		if (!(map is FastTravelMap map2))
		{
			if (map is TubeTravelMap map3)
			{
				return PaneOf(map3);
			}
			return null;
		}
		return PaneOf(map2);
	}

	private static InventoryPaneStandalone? PaneOf<T>(FastTravelMapBase<T> map)
	{
		return FieldAccess.Instance<FastTravelMapBase<T>, InventoryPaneStandalone>("pane").Get(map);
	}

	internal static bool CancelItem(object map, UISelectionListItem item)
	{
		if (map is FastTravelMap fastTravelMap)
		{
			FastTravelMapButton component = item.GetComponent<FastTravelMapButton>();
			if ((bool)component && (object)FieldAccess.Instance<FastTravelMapButtonBase<FastTravelLocations>, FastTravelMapBase<FastTravelLocations>>("parentMap").Get(component) == fastTravelMap)
			{
				return FieldAccess.Instance<FastTravelMapButtonBase<FastTravelLocations>, FastTravelLocations>("targetLocation").Get(component) == FastTravelLocations.None;
			}
			return false;
		}
		if (map is TubeTravelMap tubeTravelMap)
		{
			TubeTravelMapButton component2 = item.GetComponent<TubeTravelMapButton>();
			if ((bool)component2 && (object)FieldAccess.Instance<FastTravelMapButtonBase<TubeTravelLocations>, FastTravelMapBase<TubeTravelLocations>>("parentMap").Get(component2) == tubeTravelMap)
			{
				return FieldAccess.Instance<FastTravelMapButtonBase<TubeTravelLocations>, TubeTravelLocations>("targetLocation").Get(component2) == TubeTravelLocations.None;
			}
			return false;
		}
		return false;
	}

	internal static IEnumerable<object> Readers(object map)
	{
		if (!(map is FastTravelMap map2))
		{
			if (!(map is TubeTravelMap map3))
			{
				return Array.Empty<object>();
			}
			return Readers(map3);
		}
		return Readers(map2);
	}

	private static IEnumerable<object> Readers<T>(FastTravelMapBase<T> map)
	{
		HashSet<object> result = new HashSet<object>(ReferenceComparer<object>.Instance);
		Add(map, result);
		Add(FieldAccess.Instance<FastTravelMapBase<T>, InventoryPaneStandalone>("pane").Get(map), result);
		Add(FieldAccess.Instance<FastTravelMapBase<T>, UISelectionList>("list").Get(map), result);
		return result;
	}

	private static void Add(Component root, HashSet<object> result)
	{
		if (!root || !result.Add(root))
		{
			return;
		}
		if (root is InventoryPaneStandalone instance)
		{
			Add(PaneInput.Get(instance), result);
		}
		if (root is UISelectionList instance2)
		{
			List<UISelectionListItem> list = FieldAccess.Instance<UISelectionList, List<UISelectionListItem>>("listItems").Get(instance2);
			if (list != null)
			{
				foreach (UISelectionListItem item in list)
				{
					if ((bool)item)
					{
						Add(item, result);
					}
				}
			}
		}
		Component[] componentsInChildren = root.GetComponentsInChildren<Component>(includeInactive: true);
		foreach (Component component in componentsInChildren)
		{
			if (component is InventoryPaneInput || component is InventoryPaneBase || component is UISelectionList || component is UISelectionListItem)
			{
				Add(component, result);
			}
			else if (component is PlayMakerFSM playMakerFSM)
			{
				result.Add(playMakerFSM.Fsm);
			}
		}
	}

	internal static void Close(object map)
	{
		if (map is FastTravelMap map2)
		{
			Close(map2);
		}
		else if (map is TubeTravelMap map3)
		{
			Close(map3);
		}
	}

	private static void Close<T>(FastTravelMapBase<T> map)
	{
		UISelectionList uISelectionList = FieldAccess.Instance<FastTravelMapBase<T>, UISelectionList>("list").Get(map);
		if ((bool)uISelectionList)
		{
			uISelectionList.SetActive(value: false);
		}
		InventoryPaneStandalone inventoryPaneStandalone = FieldAccess.Instance<FastTravelMapBase<T>, InventoryPaneStandalone>("pane").Get(map);
		if ((bool)inventoryPaneStandalone)
		{
			inventoryPaneStandalone.PaneEnd();
		}
	}
}

using System.Collections.Generic;
using UnityEngine;

/// <summary>Award miniatures stand on plinths outside the buildable plot.</summary>
internal sealed class InteriorWorkshopTrophies
{
    readonly GridSystem grid;
    Material awardMaterial;
    readonly GameObject[] awards = new GameObject[3];
    static readonly Color[] Metals = {
        new Color(.9f, .52f, .23f), new Color(.65f, .82f, .9f), new Color(1f, .79f, .26f)
    };
    static readonly string[] Titles = { "Bedside light", "Table for two", "Reading corner" };

    public InteriorWorkshopTrophies(GridSystem grid) => this.grid = grid;

    public static string Names(int mask)
    {
        var names = new List<string>(3);
        for (int i = 0; i < Titles.Length; i++)
            if ((mask & (1 << i)) != 0) names.Add(Titles[i]);
        return string.Join("  /  ", names);
    }

    public void Display(int mask)
    {
        if (grid == null) return;
        for (int i = 0; i < awards.Length; i++)
        {
            bool visible = (mask & (1 << i)) != 0;
            if (visible && awards[i] == null) awards[i] = MakeAward(i);
            if (awards[i] != null) awards[i].SetActive(visible);
        }
    }

    public void Dispose()
    {
        foreach (var award in awards)
            if (award != null) Object.Destroy(award);
        if (awardMaterial != null) Object.Destroy(awardMaterial);
    }

    GameObject MakeAward(int index)
    {
        var award = new GameObject("Studio trophy - " + Titles[index]);
        award.transform.SetParent(grid.transform, false);
        award.transform.localPosition = new Vector3(grid.width * grid.cellSize * .5f + (index - 1) * 1.3f, 0f, -.85f);
        var t = award.transform;
        Color metal = Metals[index];
        Part(t, PrimitiveType.Cylinder, new Vector3(0, .12f, 0), new Vector3(.94f, .12f, .94f), new Color(.13f, .15f, .19f));
        Part(t, PrimitiveType.Cylinder, new Vector3(0, .26f, 0), new Vector3(.79f, .035f, .79f), metal);
        if (index == 1)
        {
            // Two chairs on either side of a dining table.
            Part(t, PrimitiveType.Cube, new Vector3(0, .67f, 0), new Vector3(.43f, .09f, .53f), metal);
            Part(t, PrimitiveType.Cube, new Vector3(0, .46f, 0), new Vector3(.09f, .34f, .12f), metal);
            for (int side = -1; side <= 1; side += 2)
            {
                Part(t, PrimitiveType.Cube, new Vector3(side * .36f, .47f, 0), new Vector3(.21f, .28f, .25f), metal);
                Part(t, PrimitiveType.Cube, new Vector3(side * .44f, .64f, 0), new Vector3(.06f, .23f, .25f), metal);
            }
        }
        else if (index == 0)
        {
            Part(t, PrimitiveType.Cylinder, new Vector3(0, .50f, 0), new Vector3(.10f, .21f, .10f), metal);
            Part(t, PrimitiveType.Sphere, new Vector3(0, .79f, 0), new Vector3(.52f, .35f, .52f), metal);
        }
        else
        {
            Part(t, PrimitiveType.Cylinder, new Vector3(-.19f, .68f, 0), new Vector3(.09f, .39f, .09f), metal);
            Part(t, PrimitiveType.Cube, new Vector3(.02f, 1.05f, 0), new Vector3(.50f, .09f, .1f), metal);
            Part(t, PrimitiveType.Sphere, new Vector3(.25f, .92f, 0), new Vector3(.30f, .24f, .30f), metal);
        }
        return award;
    }

    void Part(Transform parent, PrimitiveType type, Vector3 position, Vector3 scale, Color color)
    {
        var part = GameObject.CreatePrimitive(type);
        part.transform.SetParent(parent, false);
        part.transform.localPosition = position;
        part.transform.localScale = scale;
        var collider = part.GetComponent<Collider>();
        collider.enabled = false;
        Object.Destroy(collider);
        var colors = new MaterialPropertyBlock();
        colors.SetColor("_BaseColor", color);
        colors.SetColor("_Color", color);
        if (awardMaterial == null) awardMaterial = GridSystem.CreateLitMaterial(Color.white);
        var renderer = part.GetComponent<Renderer>();
        renderer.sharedMaterial = awardMaterial;
        renderer.SetPropertyBlock(colors);
    }
}

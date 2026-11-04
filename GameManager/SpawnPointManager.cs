using UnityEngine;
using System.Collections.Generic;

public class SpawnPointManager : MonoBehaviour
{
    public static SpawnPointManager Instance { get; private set; }

    public Transform[] allyFrontRowSpawnPoints;
    public Transform[] allyBackRowSpawnPoints;
    public Transform[] enemyFrontRowSpawnPoints;
    public Transform[] enemyBackRowSpawnPoints;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            if (GetComponent<BattlePresentationDirector>() == null)
                gameObject.AddComponent<BattlePresentationDirector>();

            DontDestroyOnLoad(gameObject);
        }
        else
        {
            Destroy(gameObject);
        }
    }

    public Transform[] GetAllySpawnPoints(int frontCount, int backCount)
    {
        List<Transform> spawnPoints = new List<Transform>();
        List<int> frontPositions = GetPositions(frontCount);
        List<int> backPositions = GetPositions(backCount);

        foreach (int pos in frontPositions)
        {
            spawnPoints.Add(allyFrontRowSpawnPoints[pos]);
        }
        foreach (int pos in backPositions)
        {
            spawnPoints.Add(allyBackRowSpawnPoints[pos]);
        }
        return spawnPoints.ToArray();
    }

    public Transform[] GetEnemySpawnPoints(int frontCount, int backCount)
    {
        List<Transform> spawnPoints = new List<Transform>();
        List<int> frontPositions = GetPositions(frontCount);
        List<int> backPositions = GetPositions(backCount);

        foreach (int pos in frontPositions)
        {
            spawnPoints.Add(enemyFrontRowSpawnPoints[pos]);
        }
        foreach (int pos in backPositions)
        {
            spawnPoints.Add(enemyBackRowSpawnPoints[pos]);
        }
        return spawnPoints.ToArray();
    }

    public Transform GetFormationSpawnPoint(bool ally, bool front, int lane)
    {
        var points = ally ? (front ? allyFrontRowSpawnPoints : allyBackRowSpawnPoints)
            : (front ? enemyFrontRowSpawnPoints : enemyBackRowSpawnPoints);
        return points != null && lane >= 0 && lane < points.Length ? points[lane] : null;
    }

    public int GetFormationLane(Transform point)
    {
        foreach (var row in new[] { allyFrontRowSpawnPoints, allyBackRowSpawnPoints, enemyFrontRowSpawnPoints, enemyBackRowSpawnPoints })
        {
            int index = row == null ? -1 : System.Array.IndexOf(row, point);
            if (index >= 0) return index;
        }
        return -1;
    }

    private List<int> GetPositions(int count)
    {
        var positions = new List<int>();
        for (int i = 0; i < count && i < FormationUtility.LaneCount; i++)
            positions.Add(FormationUtility.DefaultLaneOrder[i]);
        positions.Sort();
        return positions;
    }
}

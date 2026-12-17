using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

#region Server Communication Models

[Serializable]
public class InitData
{
    public string id = "initData";
    public ServerGameData gameData;
    public ServerFeatures features;
    public ServerUIData uiData;
    public ServerInitState state;
    public ServerPlayer player;
    public JackpotData jackpotData;
}

[Serializable]
public class JackpotData
{
    public JackpotValues values;//jackpotfeature

}

[Serializable]
public class JackpotValues
{
    public string miniJackpot;
    public string minorJackpot;
    public string majorJackpot;
    public string grandJackpot;
}

[Serializable]
public class JackpotSyncData
{
    public string gameId;
    public JackpotValues values;
}

[Serializable]
public class ServerGameData
{
    public List<List<int>> lines;
    public List<double> bets;
    public List<double> totalBets;
    public int creditDivisor;
    public int totalLines;
    public ServerMatrixSize matrix;
}

[Serializable]
public class ServerMatrixSize
{
    public int x;
    public int y;
}

[Serializable]
public class ServerInitState
{
    public int freeSpinsRemaining;
    public bool isFreeGame;
    public List<int> batSockets;
    public List<int> wildReelSpins;
    public Newtonsoft.Json.Linq.JToken bonus;
}

[Serializable]
public class ServerFeatures
{
    public WildFeature wild;
    public TwinFeature twin;
    public BatFeature bat;
    public ScatterFeature scatter;
    public BonusSymbolFeature bonusSymbol;
    public VampireSecretFeature vampireSecret;
    public USpinFeature uSpin;
    public MoneyBagFeature moneyBag;
    public FreeGamesFeature freeGames;
    public int betMultiplier;
    public int maxWinMultiplier;
    public int minWinMultiplier;
}

[Serializable]
public class WildFeature
{
    public int symbolId;
    public List<int> substituteAllExcept;
}

[Serializable]
public class TwinFeature
{
    public bool enabled;
    public int reels;
    public int adjacent;
}

[Serializable]
public class BatFeature
{
    public int sockets;
    public List<int> wildReelSpins;
}

[Serializable]
public class ScatterFeature
{
    public int symbolId;
    public int minTriggerCount;
}

[Serializable]
public class BonusSymbolFeature
{
    public int symbolId;
    public int minTriggerCount;
}

[Serializable]
public class VampireSecretFeature
{
    public bool enabled;
    public bool prizesKnown;
    public List<VampireSecretRow> rows;
}

[Serializable]
public class VampireSecretRow
{
    public int itemCount;
    public List<double> prizes;
    public int climbs;
}

[Serializable]
public class USpinFeature
{
    public bool enabled;
    public int minTrigger;
    public int symbolId;
    public List<USpinSegment> segments;
}

[Serializable]
public class USpinSegment
{
    public int sliceIndex;
    public string type;
    public double multiplier;
    public int freeGames;
}

[Serializable]
public class MoneyBagFeature
{
    public bool enabled;
    public int minTrigger;
    public int symbolId;
    public int bagCount;
}

[Serializable]
public class FreeGamesFeature
{
    public bool enabled;
    public bool retrigger;
    public bool spinsKnown;
    public Dictionary<int, int> spinsByCount;
    public double multiplier = 1;
    public int spinsCount;
    public int maxFreeSpins;
    public int triggerCount;
    public int extraWildCount;
    public int wildStackHeight;
    public int retriggerSpinsCount;
}

[Serializable]
public class ExtraSpinsData
{
    [JsonProperty("2")] public int _2; // Keep for safety/compatibility with UI
    [JsonProperty("3")] public int _3;
    [JsonProperty("4")] public int _4;
    [JsonProperty("5")] public int _5;
}

[Serializable]
public class ServerUIData
{
    public PaylineData paylines;
}

[Serializable]
public class PaylineData
{
    public List<ServerSymbolInfo> symbols;
}

[Serializable]
public class ServerSymbolInfo
{
    public int id;
    public string name;
    public string group;
    public int minMatch;
    public List<double> payout;
    public List<double> multiplier;
    public string description;
}


[Serializable]
public class ServerPlayer
{
    public double balance;
}

// ============================================================================
// FIXED: Server Response Models - Must match actual server JSON structure
// ============================================================================

[Serializable]
public class ServerSpinResponse
{
    public string id = "ResultData";
    public bool success;
    public List<List<string>> matrix; // Root level matrix sent by server
    public ServerPlayerBalance player;
    public ServerPayload payload;
}

[Serializable]
public class ServerPlayerBalance
{
    public double? balance; // Nullable because server sends null
}

[Serializable]
public sealed class ServerBonusState
{
    public bool active;
    public int row = -1;
    public List<int> itemCounts;
    public double totalBonusWin;
}

[Serializable]
public sealed class ServerBonusResponse
{
    public ServerPlayerBalance player;
    public ServerBonusPickResult payload;
}

[Serializable]
public sealed class ServerBonusPickResult
{
    [JsonProperty(Required = Required.Always)] public int row;
    [JsonProperty(Required = Required.Always)] public int index;
    [JsonProperty(Required = Required.Always)] public string pickType;
    [JsonProperty(Required = Required.Always)] public double multiplier;
    [JsonProperty(Required = Required.Always)] public double win;
    [JsonProperty(Required = Required.Always)] public double totalBonusWin;
    [JsonProperty(Required = Required.Always)] public bool isOver;
    public int nextRow = -1;
    public List<ServerBonusReveal> unclicked;
    public Dictionary<int, List<ServerBonusReveal>> unclickedRows;
    public int? freeSpinsRemaining;
    public ServerBonusState bonusState;
}

[Serializable]
public sealed class ServerBonusReveal
{
    [JsonProperty(Required = Required.Always)] public int index;
    [JsonProperty(Required = Required.Always)] public string pickType;
    [JsonProperty(Required = Required.Always)] public double multiplier;
    [JsonProperty(Required = Required.Always)] public double value;
}

[Serializable]
public class ServerPayload
{
    public List<List<string>> matrix;
    public List<List<bool>> bats;
    public List<int> twinReels;
    public List<int> wildReels;
    public ServerSymbolTrigger scatter;
    public ServerSymbolTrigger bonus;
    public bool bonusActive;
    public Newtonsoft.Json.Linq.JToken bonusState;
    public List<int> batSockets;
    public ServerBatFeatureResult batFeature;
    public List<int> wildReelSpins;
    public bool isFreeSpin;
    public double? totalFreeSpinsWin;
    public double winAmount;
    public List<ServerLineWin> lineWins;
    [JsonProperty("scatterWinAmount")]
    public double scatterWin;
    public double? outBalance;
    public int activeLines;
    public int freeSpinsRemaining;
    public bool isFreeSpinActive;
    [JsonProperty("isFreeSpinTriggered")]
    public bool isFreeSpinsTriggered;
    public int freeSpinsAwarded;
    public ServerFreeGamesState freeGames;
    public double globalMultiplier = 1;
}

[Serializable]
public class ServerBatFeatureResult
{
    public bool triggered;
    public List<ServerBatReelAward> triggers;
}

[Serializable]
public class ServerBatReelAward
{
    public int? reel;
    public int spinsAwarded;
}

[Serializable]
public class ServerSymbolTrigger
{
    public bool triggered;
    public int count;
    public List<ServerLineWinPosition> positions;
}

[Serializable]
public class ServerFreeGamesState
{
    public bool triggered;
    public bool retriggered;
    public bool active;
    public bool isCompleted;
    public int spinsRemaining;
    public int totalSpins;
    public double? totalWinCash;
    public double? gameWin;
    public double? featureWin;
    public double? totalWin;
    public double multiplier = 1;
}

[Serializable]
public class ServerLineWin
{
    public int lineIndex;
    public List<ServerLineWinPosition> positions;
    public string symbolId;
    public string symbolName;
    public double payout;
    public double? winInCash;
    public int matchCount;
}

[Serializable]
public class ServerLineWinPosition
{
    public int? row;
    public int? col;
    // Legacy server format: [row, column].
    public List<int> position;
}

[Serializable]
public class ServerUSpinResult
{
    public bool triggered;
    public ServerUSpinResultDetail result;
}

[Serializable]
public class ServerUSpinResultDetail
{
    public int sliceIndex;
    public string type;
    public double multiplierAwarded;
    public int freeGamesAwarded;
    public double winInCash;
}

[Serializable]
public class ServerMoneyBagResult
{
    public bool triggered;
    public ServerMoneyBagResultDetail result;
}

[Serializable]
public class ServerMoneyBagResultDetail
{
    public int pickedIndex;
    public List<int> revealed;
    public int creditsAwarded;
    public double winInCash;
}

[Serializable]
public class ServerFreeGamesResult
{
    public bool triggered;
    public int totalAwarded;
    public int played;
    public double totalFreeGamesWin;
}

// ============================================================================
// Client-Side Spin Request
// ============================================================================

[Serializable]
public class SpinRequest
{
    public string type = "SPIN";
    public SpinPayload payload;
}

[Serializable]
public class SpinPayload
{
    public int betIndex;
    public bool isFreeSpin;
}

[Serializable]
public class JackpotOpenRequest
{
    public string type = "JACKPOT_OPEN";
    public JackpotOpenPayload payload = new JackpotOpenPayload();
}

[Serializable]
public class JackpotOpenPayload
{
  public string tier;
}


#endregion

#region Game Configuration (Client Side Converted)

[Serializable]
public class GameConfig
{
    public int reelCount = 6;
    public int rowCount = 4;
    public int symbolCount = 14;
    public int paylineCount = 80;
    public List<List<int>> paylines;
    public List<double> availableBets;
    public List<double> totalBets;
    public int creditDivisor;
    public ServerFeatures features;
    public List<SymbolInfo> symbols;

    public int wildSymbolId = 0;
    public int scatterSymbolId = 1;
    public int bonusSymbolId = 2;
    public int initialFreeSpins;
    public FreeGamesFeature freeGames;
}

[Serializable]
public class SymbolInfo
{
    public int id;
    public string name;
    public string description;
    public string group;
    public List<double> payouts;
    public List<double> multipliers;
    public bool isWild;
    public bool isScatter;
    public int minMatch;
}

#endregion

#region Player & Game State (Client Side)

[Serializable]
public class PlayerData
{
    public double balance;
    public int currentBetIndex;
}

[Serializable]
public class SpinResult
{
    public ServerInitState serverState;
    public ServerPayload serverPayload;
    public HashSet<int> wildReels;
    public HashSet<int> batAwardedReels;
    public List<int> wildReelSpins;
    public double? totalFreeSpinsWin;
    public List<List<int>> resultMatrix;  // Client uses int matrix
    public double winAmount;
    public List<WinLine> winLines;
    public PlayerData playerData;
    public FreeSpinData freeSpinData;
    public ScatterData scatterData;
    public ServerFreeGamesState freeGames;
    public int serverSpinsRemaining;
    public bool isFreeSpinActive;
    public int activeLines;
    public double scatterWin;
    public double globalMultiplier = 1;
}

[Serializable]
public class WinLine
{
    public int lineId;
    public int symbolId;
    public List<int> positions;  // Flat list: [row * reelCount + col]
    public double winAmount;
}

[Serializable]
public class FreeSpinData
{
    public bool isTriggered;
    public int spinsAwarded;
    public int remainingSpins;
    public bool isBought;
}

[Serializable]
public class ScatterData
{
    public bool isTriggered;
    public int scatterCount;
    public double winAmount;
}

[Serializable]
public class OverlayScatterData
{
    public bool isTriggered;
    public int count;
    public int extraSpins;
    public List<List<int>> positions;
}

[Serializable]
public class USpinResultData
{
    public bool triggered;
    public int sliceIndex;
    public string type;
    public double multiplierAwarded;
    public int freeGamesAwarded;
    public double winInCash;
}

[Serializable]
public class MoneyBagResultData
{
    public bool triggered;
    public int pickedIndex;
    public List<int> revealed;
    public int creditsAwarded;
    public double winInCash;
}

#endregion

#region Platform Communication

[Serializable]
public class AuthData
{
    public string token;
    public string socketURL;
    public string nameSpace;
}

#endregion

#region Enums

public enum GameState
{
    Initializing,
    Idle,
    Spinning,
    Stopping,
    ShowingWin,
    FreeSpinMode
}

public enum SpinSpeed
{
    Normal,
    Turbo,
    QuickSpin
}

public enum WinPopupType
{
    RegularWin = 0,       // Normal credit win
    FreeSpinTrigger = 2,  // Free spins awarded by Scatter symbols
    MoneyBagCollect = 3,  // Money bag feature collect
    FreeSpinComplete = 4  // All free spins completed
}

#endregion

#region Helper Classes for Conversion

/// <summary>
/// Converts server data to client GameConfig
/// </summary>
public static class InitDataConverter
{
    internal static GameConfig ConvertToGameConfig(InitData serverData)
    {
        ValidateInitData(serverData);

        ServerGameData data = serverData.gameData;
        ServerFeatures features = serverData.features;

        int initialFreeSpins = 0;
        if (features.freeGames.spinsKnown &&
            features.freeGames.spinsByCount != null)
        {
            features.freeGames.spinsByCount.TryGetValue(
                features.scatter.minTriggerCount,
                out initialFreeSpins);
        }

        var config = new GameConfig
        {
            reelCount = data.matrix.x,
            rowCount = data.matrix.y,
            symbolCount = serverData.uiData.paylines.symbols.Count,
            paylineCount = data.totalLines,
            paylines = data.lines,
            availableBets = data.bets,
            totalBets = data.totalBets,
            creditDivisor = data.creditDivisor,
            features = features,
            freeGames = features.freeGames,
            wildSymbolId = features.wild.symbolId,
            scatterSymbolId = features.scatter.symbolId,
            bonusSymbolId = features.bonusSymbol.symbolId,
            initialFreeSpins = initialFreeSpins,
            symbols = new List<SymbolInfo>()
        };

        foreach (ServerSymbolInfo symbol in serverData.uiData.paylines.symbols)
        {
            var payouts = new double[config.reelCount + 1];
            symbol.payout.CopyTo(payouts, payouts.Length - symbol.payout.Count);

            config.symbols.Add(new SymbolInfo
            {
                id = symbol.id,
                name = symbol.name,
                description = symbol.description,
                group = symbol.group,
                minMatch = symbol.minMatch,
                payouts = payouts.ToList(),
                multipliers = symbol.minMatch > 0
                    ? payouts.Skip(symbol.minMatch).ToList()
                    : new List<double>(),
                isWild = symbol.id == config.wildSymbolId,
                isScatter = symbol.id == config.scatterSymbolId
            });
        }

        return config;
    }

    private static void ValidateInitData(InitData serverData)
    {
        if (serverData == null ||
            !string.Equals(serverData.id, "initData", StringComparison.OrdinalIgnoreCase) ||
            serverData.gameData?.matrix == null ||
            serverData.uiData?.paylines?.symbols == null ||
            serverData.player == null || serverData.state == null)
        {
            throw new ArgumentException("Initialization payload is missing required game, symbol, player, or state data.");
        }

        ServerGameData data = serverData.gameData;
        if (data.matrix.x <= 0 || data.matrix.y <= 0 ||
            data.totalLines <= 0 || data.lines == null || data.lines.Count != data.totalLines ||
            data.lines.Any(line => line == null || line.Count != data.matrix.x ||
                line.Any(row => row < 0 || row >= data.matrix.y)))
        {
            throw new ArgumentException("Initialization paylines do not match the declared matrix and totalLines.");
        }

        if (data.creditDivisor <= 0 || data.bets == null || data.bets.Count == 0 ||
            data.totalBets == null || data.totalBets.Count != data.bets.Count ||
            data.bets.Any(bet => !IsNonNegativeFinite(bet) || bet == 0) ||
            data.totalBets.Any(bet => !IsNonNegativeFinite(bet) || bet == 0) ||
            !IsNonNegativeFinite(serverData.player.balance))
        {
            throw new ArgumentException("Initialization bets, totalBets, creditDivisor, or balance are invalid.");
        }

        List<ServerSymbolInfo> symbols = serverData.uiData.paylines.symbols;
        if (symbols.Count == 0 ||
            symbols.Any(symbol => symbol == null || symbol.id < 0 ||
                !HasValidPayouts(symbol, data.matrix.x)) ||
            symbols.Select(symbol => symbol.id).Distinct().Count() != symbols.Count)
        {
            throw new ArgumentException("Initialization symbols must have unique IDs and valid payout tables.");
        }

        ServerFeatures features = serverData.features;
        if (features?.wild == null || features.twin == null || features.bat == null ||
            features.scatter == null || features.freeGames == null ||
            features.bonusSymbol == null || features.vampireSecret == null)
        {
            throw new ArgumentException("Initialization payload is missing Dark Castle feature settings.");
        }

        var symbolIds = new HashSet<int>(symbols.Select(symbol => symbol.id));
        if (!symbolIds.Contains(features.wild.symbolId) ||
            !symbolIds.Contains(features.scatter.symbolId) ||
            !symbolIds.Contains(features.bonusSymbol.symbolId) ||
            features.wild.substituteAllExcept == null ||
            features.wild.substituteAllExcept.Any(id => !symbolIds.Contains(id)) ||
            features.scatter.minTriggerCount <= 0 || features.bonusSymbol.minTriggerCount <= 0 ||
            (features.twin.enabled && (features.twin.reels != data.matrix.x ||
                features.twin.adjacent <= 0 || features.twin.adjacent > data.matrix.x)) ||
            features.bat.sockets <= 0 || features.bat.wildReelSpins == null ||
            features.bat.wildReelSpins.Count == 0 || features.bat.wildReelSpins.Any(spins => spins <= 0) ||
            features.freeGames.spinsByCount == null ||
            features.freeGames.spinsByCount.Any(entry => entry.Key <= 0 || entry.Value <= 0) ||
            (features.freeGames.enabled && features.freeGames.spinsKnown &&
                !features.freeGames.spinsByCount.ContainsKey(features.scatter.minTriggerCount)) ||
            features.vampireSecret.rows == null ||
            (features.vampireSecret.enabled && features.vampireSecret.rows.Count == 0) ||
            features.vampireSecret.rows.Any(row => row == null || row.itemCount <= 0 ||
                row.climbs < 0 || row.climbs > row.itemCount || row.prizes == null ||
                row.prizes.Count == 0 || row.prizes.Any(prize => !IsNonNegativeFinite(prize))))
        {
            throw new ArgumentException("Initialization feature settings contain invalid symbol IDs or values.");
        }

        ServerInitState state = serverData.state;
        if (state.freeSpinsRemaining < 0 ||
            state.batSockets == null || state.batSockets.Count != data.matrix.x ||
            state.batSockets.Any(sockets => sockets < 0) ||
            state.wildReelSpins == null || state.wildReelSpins.Count != data.matrix.x ||
            state.wildReelSpins.Any(spins => spins < 0))
        {
            throw new ArgumentException("Initialization state must contain nonnegative counters for every reel.");
        }
    }

    private static bool HasValidPayouts(ServerSymbolInfo symbol, int reelCount)
    {
        if (symbol.minMatch < 0 || symbol.minMatch > reelCount || symbol.payout == null)
        {
            return false;
        }

        int compactPayoutCount = symbol.minMatch == 0
            ? 0
            : reelCount - symbol.minMatch + 1;

        return (symbol.payout.Count == reelCount + 1 ||
                symbol.payout.Count == compactPayoutCount) &&
               symbol.payout.All(IsNonNegativeFinite);
    }

    private static bool IsNonNegativeFinite(double value)
    {
        return !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0;
    }

    internal static PlayerData ConvertToPlayerData(ServerPlayer serverPlayer, int defaultBetIndex = 0)
    {
        return new PlayerData
        {
            balance = serverPlayer.balance,
            currentBetIndex = defaultBetIndex
        };
    }

    /// <summary>
    /// Converts server response to client SpinResult
    /// </summary>
    internal static SpinResult ConvertServerResponseToSpinResult(ServerSpinResponse serverResponse, double currentBalance, GameConfig gameConfig)
    {
        if (serverResponse?.payload == null)
        {
            throw new ArgumentException("Spin response is missing payload data.");
        }

        double winAmount = serverResponse.payload.winAmount;
        double newBalance = serverResponse.player?.balance
            ?? serverResponse.payload.outBalance
            ?? CalculateNewBalance(currentBalance, winAmount);
        List<List<int>> resultMatrix = ConvertMatrix(
            serverResponse.payload.matrix ?? serverResponse.matrix, gameConfig);
        int reelCount = resultMatrix.Count;
        List<int> wildReelSpins = ReadWildReelSpins(serverResponse.payload, reelCount);
        List<WinLine> winLines = ConvertWinningLines(serverResponse.payload.lineWins, gameConfig);
        int scatterCount = CountSymbol(resultMatrix, gameConfig?.scatterSymbolId ?? 1);
        FreeSpinData freeSpinData = ConvertFreeSpinData(serverResponse.payload);
        bool isFreeSpinTriggered = freeSpinData != null && freeSpinData.isTriggered;

        if (serverResponse.payload.scatterWin > 0 && scatterCount > 0)
        {
            winLines.Add(new WinLine
            {
                lineId = -1,
                symbolId = gameConfig?.scatterSymbolId ?? 1,
                positions = FindSymbolPositions(resultMatrix, gameConfig?.scatterSymbolId ?? 1),
                winAmount = serverResponse.payload.scatterWin
            });
        }

        var result = new SpinResult
        {
            serverPayload = serverResponse.payload,
            wildReels = new HashSet<int>(serverResponse.payload.wildReels
                ?.Where(reel => reel >= 0 && reel < reelCount) ?? Enumerable.Empty<int>()),
            batAwardedReels = ReadBatAwardedReels(serverResponse.payload.batFeature, wildReelSpins),
            wildReelSpins = wildReelSpins,
            totalFreeSpinsWin = serverResponse.payload.totalFreeSpinsWin,
            serverState = serverResponse.payload.batSockets != null && serverResponse.payload.wildReelSpins != null
                ? new ServerInitState
                {
                    freeSpinsRemaining = Math.Max(0, serverResponse.payload.freeSpinsRemaining),
                    isFreeGame = serverResponse.payload.freeSpinsRemaining > 0,
                    batSockets = serverResponse.payload.batSockets,
                    wildReelSpins = wildReelSpins,
                    bonus = serverResponse.payload.bonusState
                }
                : null,
            resultMatrix = resultMatrix,
            winAmount = winAmount,
            winLines = winLines,

            playerData = new PlayerData
            {
                balance = newBalance,
                currentBetIndex = 0
            },

            freeSpinData = freeSpinData,

            scatterData = (serverResponse.payload.scatterWin > 0 || isFreeSpinTriggered)
                ? new ScatterData
                {
                    isTriggered = isFreeSpinTriggered,
                    scatterCount = scatterCount,
                    winAmount = serverResponse.payload.scatterWin
                }
                : null,

            freeGames = serverResponse.payload.freeGames,
            serverSpinsRemaining = serverResponse.payload.freeGames?.isCompleted == true
                ? 0
                : Math.Max(0, serverResponse.payload.freeGames?.spinsRemaining
                    ?? serverResponse.payload.freeSpinsRemaining),
            isFreeSpinActive = serverResponse.payload.freeGames != null
                ? serverResponse.payload.freeGames.active && !serverResponse.payload.freeGames.isCompleted
                : serverResponse.payload.isFreeSpinActive || serverResponse.payload.freeSpinsRemaining > 0,
            activeLines = serverResponse.payload.activeLines > 0
                ? serverResponse.payload.activeLines : gameConfig?.paylineCount ?? 0,
            scatterWin = serverResponse.payload.scatterWin,
            globalMultiplier = serverResponse.payload.globalMultiplier > 0
                ? serverResponse.payload.globalMultiplier
                : 1
        };

        return result;
    }

    private static List<int> ReadWildReelSpins(ServerPayload payload, int reelCount)
    {
        List<int> counts = payload.wildReelSpins;
        if (counts == null)
            return null;

        if (counts.Count == reelCount && counts.All(count => count >= 0))
            return counts;

        UnityEngine.Debug.LogWarning("[Wild] Invalid remaining-spin counters.");
        return null;
    }

    private static HashSet<int> ReadBatAwardedReels(ServerBatFeatureResult feature, IReadOnlyList<int> wildReelSpins)
    {
        var reels = new HashSet<int>();
        if (feature?.triggered != true || feature.triggers == null || wildReelSpins == null)
            return reels;

        foreach (ServerBatReelAward award in feature.triggers)
        {
            if (award?.reel is int reel && reel >= 0 && reel < wildReelSpins.Count &&
                award.spinsAwarded > 0 && wildReelSpins[reel] > 0)
            {
                reels.Add(reel);
            }
        }

        return reels;
    }

    private static FreeSpinData ConvertFreeSpinData(ServerPayload payload)
    {
        ServerFreeGamesState state = payload.freeGames;
        bool triggered = state != null
            ? state.triggered || state.retriggered
            : payload.isFreeSpinsTriggered || payload.scatter?.triggered == true;

        if (!triggered) return null;

        return new FreeSpinData
        {
            isTriggered = true,
            // Retrigger awards are the change in totalSpins, resolved against
            // the previous session total by GameManager.
            spinsAwarded = state == null
                ? Math.Max(0, payload.freeSpinsAwarded > 0
                    ? payload.freeSpinsAwarded : payload.isFreeSpin ? 0 : payload.freeSpinsRemaining)
                : state.retriggered
                    ? 0
                    : Math.Max(0, state.totalSpins),
            remainingSpins = Math.Max(0, state?.spinsRemaining ?? payload.freeSpinsRemaining),
            isBought = false
        };
    }

    private static List<List<int>> ConvertMatrix(List<List<string>> serverMatrix, GameConfig gameConfig)
    {
        int rowCount = gameConfig != null ? gameConfig.rowCount : 4;

        if (serverMatrix == null || serverMatrix.Count == 0)
        {
            UnityEngine.Debug.LogError("Invalid server matrix: matrix is null or empty");
            return GenerateDefaultMatrix(rowCount, gameConfig?.reelCount ?? 6);
        }

        int totalRows = serverMatrix.Count;
        int totalCols = serverMatrix[0]?.Count ?? 0;

        if (totalRows != rowCount || totalCols != (gameConfig?.reelCount ?? 6) ||
            serverMatrix.Any(row => row == null || row.Count != totalCols))
            throw new ArgumentException("Spin matrix dimensions do not match game:init.");

        var matrix = new List<List<int>>();

        for (int col = 0; col < totalCols; col++)
        {
            var column = new List<int>();
            for (int row = 0; row < totalRows; row++)
            {
                if (serverMatrix[row] == null || col >= serverMatrix[row].Count)
                {
                    UnityEngine.Debug.LogError($"Invalid server data at row {row}, col {col}");
                    column.Add(0);
                    continue;
                }

                string symbolStr = serverMatrix[row][col];
                if (!int.TryParse(symbolStr, out int symbolId))
                {
                    UnityEngine.Debug.LogError($"Failed to parse symbol: {symbolStr}");
                    column.Add(0);
                    continue;
                }

                column.Add(symbolId);
            }
            matrix.Add(column);
        }

        return matrix;
    }

    private static List<List<int>> GenerateDefaultMatrix(int rowCount, int reelCount)
    {
        var matrix = new List<List<int>>();
        for (int col = 0; col < reelCount; col++)
        {
            var column = new List<int>();
            for (int row = 0; row < rowCount; row++)
            {
                column.Add(0);
            }
            matrix.Add(column);
        }
        return matrix;
    }

    private static List<WinLine> ConvertWinningLines(List<ServerLineWin> serverLineWins, GameConfig gameConfig)
    {
        var winLines = new List<WinLine>();
        if (serverLineWins == null) return winLines;

        int reelCount = gameConfig?.reelCount ?? 6;
        foreach (var serverLineWin in serverLineWins)
        {
            var flatPositions = new List<int>();
            if (serverLineWin.positions != null)
            {
                foreach (var positionData in serverLineWin.positions)
                {
                    if (positionData == null) continue;
                    int? rowValue = positionData.row ?? (positionData.position?.Count >= 2
                        ? (int?)positionData.position[0] : null);
                    int? columnValue = positionData.col ?? (positionData.position?.Count >= 2
                        ? (int?)positionData.position[1] : null);
                    if (!rowValue.HasValue || !columnValue.HasValue) continue;
                    int row = rowValue.Value;
                    int column = columnValue.Value;
                    if (row < 0 || row >= (gameConfig?.rowCount ?? 4) || column < 0 || column >= reelCount)
                        throw new ArgumentException("Winning position is outside the configured matrix.");
                    flatPositions.Add(row * reelCount + column);
                }
            }

            int.TryParse(serverLineWin.symbolId, out int symbolId);

            winLines.Add(new WinLine
            {
                lineId = serverLineWin.lineIndex,
                symbolId = symbolId,
                positions = flatPositions,
                winAmount = serverLineWin.winInCash ?? serverLineWin.payout
            });
        }

        return winLines;
    }

    private static int CountSymbol(List<List<int>> matrix, int symbolId)
    {
        if (matrix == null) return 0;
        return matrix.Sum(column => column?.Count(symbol => symbol == symbolId) ?? 0);
    }

    private static List<int> FindSymbolPositions(List<List<int>> matrix, int symbolId)
    {
        var positions = new List<int>();
        if (matrix == null) return positions;

        int reelCount = matrix.Count;
        for (int column = 0; column < matrix.Count; column++)
        {
            if (matrix[column] == null) continue;
            for (int row = 0; row < matrix[column].Count; row++)
            {
                if (matrix[column][row] == symbolId)
                {
                    positions.Add(row * reelCount + column);
                }
            }
        }

        return positions;
    }

    private static double CalculateNewBalance(double currentBalance, double winAmount)
    {
        // Paid spins are deducted optimistically when the spin starts. Free spins
        // have no deduction, so the same fallback is correct for both modes.
        return currentBalance + winAmount;
    }
}

#endregion

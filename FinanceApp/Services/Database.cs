using FinanceApp.Models;
using SQLite;

namespace FinanceApp.Services;

/// <summary>Acceso a la base de datos SQLite local.</summary>
public class Database
{
    private const string FileName = "finanzas.db3";
    private SQLiteAsyncConnection? _connection;
    private readonly SemaphoreSlim _initLock = new(1, 1);

    public static string DatabasePath => Path.Combine(FileSystem.AppDataDirectory, FileName);

    /// <summary>Se dispara cuando se guardan o eliminan datos (para reprogramar recordatorios).</summary>
    public event Action? Changed;

    private void RaiseChanged() => Changed?.Invoke();

    // ------------------------------------------------------------------ Respaldo / restauración

    /// <summary>Tablas que debe tener un archivo para considerarse un respaldo de la app.</summary>
    private static readonly string[] RequiredTables = ["SavingsAccounts", "Categories", "AccountMovements"];

    /// <summary>Copia consistente de la base de datos (VACUUM INTO) en <paramref name="path"/>.</summary>
    public async Task BackupToAsync(string path)
    {
        var conn = await GetConnectionAsync();
        if (File.Exists(path)) File.Delete(path);
        await conn.ExecuteAsync($"VACUUM INTO '{path.Replace("'", "''")}'");
    }

    /// <summary>¿El archivo es una base de datos de esta app? Devuelve el motivo si no lo es.</summary>
    public static string? ValidateBackup(string path)
    {
        try
        {
            using (var fs = File.OpenRead(path))
            {
                var header = new byte[16];
                if (fs.Read(header, 0, 16) < 16 || System.Text.Encoding.ASCII.GetString(header, 0, 15) != "SQLite format 3")
                    return "El archivo no es un respaldo de Mis Finanzas.";
            }
            using var check = new SQLiteConnection(path, SQLiteOpenFlags.ReadOnly);
            var tables = check.QueryScalars<string>("SELECT name FROM sqlite_master WHERE type = 'table'");
            return RequiredTables.All(t => tables.Contains(t, StringComparer.OrdinalIgnoreCase))
                ? null : "El archivo no contiene los datos de Mis Finanzas.";
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            return "No se pudo leer el archivo.";
        }
    }

    /// <summary>Reemplaza la base de datos actual por la del respaldo (se valida antes).</summary>
    public async Task RestoreFromAsync(string source)
    {
        if (ValidateBackup(source) is { } error) throw new UserMessageException(error);

        // Copia de seguridad de lo actual: si algo falla a mitad, se vuelve a ella.
        var safety = DatabasePath + ".antes-de-restaurar";
        var hasSafety = false;
        await _initLock.WaitAsync();
        try
        {
            if (File.Exists(safety)) File.Delete(safety);
            if (_connection is not null)
            {
                await _connection.ExecuteAsync($"VACUUM INTO '{safety.Replace("'", "''")}'");
                hasSafety = true;
            }
            else if (File.Exists(DatabasePath))
            {
                File.Copy(DatabasePath, safety, overwrite: true);
                hasSafety = true;
            }
            await CloseConnectionAsync();
            File.Copy(source, DatabasePath, overwrite: true);
        }
        catch
        {
            // La base actual sigue intacta salvo que la copia del respaldo se haya interrumpido.
            if (hasSafety) await PutBackAsync(safety);
            throw;
        }
        finally
        {
            _initLock.Release();
        }

        try
        {
            await GetConnectionAsync(); // crea tablas/columnas nuevas si el respaldo es de una versión anterior
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            await _initLock.WaitAsync();
            try
            {
                if (hasSafety) await PutBackAsync(safety);
            }
            finally
            {
                _initLock.Release();
            }
            throw new UserMessageException("No se pudo abrir el respaldo. Se conservaron sus datos anteriores.", ex);
        }
        RaiseChanged();
    }

    /// <summary>Cierra la conexión actual y borra los archivos auxiliares de SQLite. Llamar con <c>_initLock</c> tomado.</summary>
    private async Task CloseConnectionAsync()
    {
        if (_connection is not null)
        {
            await _connection.CloseAsync();
            _connection = null;
        }
        SQLiteAsyncConnection.ResetPool();
        foreach (var ext in new[] { "-wal", "-shm", "-journal" })
            if (File.Exists(DatabasePath + ext)) File.Delete(DatabasePath + ext);
    }

    /// <summary>Vuelve a poner la copia previa a la restauración. Llamar con <c>_initLock</c> tomado.</summary>
    private async Task PutBackAsync(string safety)
    {
        try
        {
            await CloseConnectionAsync();
            File.Copy(safety, DatabasePath, overwrite: true);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex); // la copia queda en .antes-de-restaurar para recuperarla a mano
        }
    }

    /// <summary>Sin datos propios (recién instalada): no hay cuentas, tarjetas, préstamos ni ingresos.</summary>
    public async Task<bool> IsEmptyAsync()
    {
        var conn = await GetConnectionAsync();
        return await conn.Table<SavingsAccount>().CountAsync() == 0
            && await conn.Table<CreditCard>().CountAsync() == 0
            && await conn.Table<Loan>().CountAsync() == 0
            && await conn.Table<Income>().CountAsync() == 0
            && await conn.Table<AccountMovement>().CountAsync() == 0;
    }

    private async Task<SQLiteAsyncConnection> GetConnectionAsync()
    {
        if (_connection is not null)
            return _connection;

        await _initLock.WaitAsync();
        try
        {
            if (_connection is not null)
                return _connection;

            var conn = new SQLiteAsyncConnection(DatabasePath,
                SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.Create | SQLiteOpenFlags.SharedCache);

            await conn.CreateTableAsync<Bank>();
            await conn.CreateTableAsync<SavingsAccount>();
            await conn.CreateTableAsync<Category>();
            await conn.CreateTableAsync<AccountMovement>();
            await conn.CreateTableAsync<SkippedOccurrence>();
            await conn.CreateTableAsync<PostponedOccurrence>();
            await conn.CreateTableAsync<CreditCard>();
            await conn.CreateTableAsync<CardTransaction>();
            await conn.CreateTableAsync<CardInstallment>();
            await conn.CreateTableAsync<Loan>();
            await conn.CreateTableAsync<LoanPrepayment>();
            await conn.CreateTableAsync<Income>();
            await conn.CreateTableAsync<RecurringExpense>();
            await conn.CreateTableAsync<Holiday>();
            await conn.CreateTableAsync<Debt>();
            await conn.CreateTableAsync<Investment>();
            await conn.CreateTableAsync<InvestmentEntry>();
            await conn.CreateTableAsync<Budget>();
            await conn.CreateTableAsync<SavingsGoal>();
            await conn.CreateTableAsync<NetWorthSnapshot>();

            // Valores por defecto de columnas nuevas en registros que ya existían (ver DatabaseMigrations).
            var applied = await Task.Run(() =>
            {
                var c = conn.GetConnection();
                using (c.Lock()) return DatabaseMigrations.Apply(c);
            });
            if (applied.Count > 0)
                System.Diagnostics.Debug.WriteLine($"Migraciones aplicadas: {string.Join(", ", applied)}");

            await EnsureHolidaysAsync(conn);

            if (await conn.Table<Category>().CountAsync() == 0)
                await SeedCategoriesAsync(conn);

            _connection = conn;
            return conn;
        }
        finally
        {
            _initLock.Release();
        }
    }

    /// <summary>
    /// Genera los feriados del año actual y del siguiente si ese año no tiene ninguno.
    /// Así el calendario laboral sigue siendo correcto con el paso de los años; si el usuario
    /// ya editó los feriados de un año (tiene al menos uno), no se toca.
    /// </summary>
    private static async Task EnsureHolidaysAsync(SQLiteAsyncConnection conn)
    {
        var year = DateTime.Today.Year;
        var years = (await conn.Table<Holiday>().ToListAsync()).Select(h => h.Date.Year).ToHashSet();
        var toAdd = new[] { year, year + 1 }
            .Where(y => !years.Contains(y))
            .SelectMany(HolidayGenerator.DominicanRepublic)
            .ToList();
        if (toAdd.Count > 0)
            await conn.InsertAllAsync(toAdd);
    }

    private static async Task SeedCategoriesAsync(SQLiteAsyncConnection conn)
    {
        var expense = new Dictionary<string, string[]>
        {
            ["Carro"] = ["Gasolina", "Mantenimiento", "Seguro", "Peaje", "Parqueo"],
            ["Hogar"] = ["Alquiler / Hipoteca", "Luz", "Agua", "Gas", "Internet / Cable", "Teléfono"],
            ["Comida"] = ["Supermercado", "Restaurantes", "Delivery"],
            ["Salud"] = ["Seguro médico", "Farmacia", "Consultas"],
            ["Educación"] = ["Colegiatura", "Libros / Cursos"],
            ["Entretenimiento"] = ["Suscripciones", "Salidas", "Viajes"],
            ["Personal"] = ["Ropa", "Cuidado personal", "Regalos"],
            ["Finanzas"] = ["Comisiones bancarias", "Intereses", "Préstamos"],
            ["Otros"] = []
        };
        var income = new Dictionary<string, string[]>
        {
            ["Salario"] = ["Quincena", "Bonificación", "Regalía"],
            ["Negocio / Freelance"] = [],
            ["Inversiones"] = ["Intereses", "Dividendos"],
            ["Otros ingresos"] = []
        };

        async Task Add(Dictionary<string, string[]> map, CategoryKind kind)
        {
            foreach (var (parent, children) in map)
            {
                var p = new Category { Name = parent, Kind = kind };
                await conn.InsertAsync(p);
                await conn.InsertAllAsync(children.Select(c => new Category { Name = c, Kind = kind, ParentId = p.Id }));
            }
        }

        await Add(expense, CategoryKind.Expense);
        await Add(income, CategoryKind.Income);
    }

    public async Task<List<T>> GetAllAsync<T>() where T : class, IEntity, new()
    {
        var conn = await GetConnectionAsync();
        return await conn.Table<T>().ToListAsync();
    }

    public async Task<T?> GetAsync<T>(int id) where T : class, IEntity, new()
    {
        if (id == 0) return null;
        var conn = await GetConnectionAsync();
        return await conn.FindAsync<T>(id);
    }

    public async Task SaveAsync<T>(T item) where T : class, IEntity, new()
    {
        var conn = await GetConnectionAsync();
        if (item.Id == 0)
            await conn.InsertAsync(item);
        else
            await conn.UpdateAsync(item);
        RaiseChanged();
    }

    public async Task DeleteAsync<T>(T item) where T : class, IEntity, new()
    {
        var conn = await GetConnectionAsync();
        await conn.DeleteAsync(item);
        RaiseChanged();
    }

    public async Task<List<CardTransaction>> GetCardTransactionsAsync(int cardId)
    {
        var conn = await GetConnectionAsync();
        return await conn.Table<CardTransaction>()
            .Where(t => t.CreditCardId == cardId)
            .OrderByDescending(t => t.Date)
            .ToListAsync();
    }

    public async Task<List<CardInstallment>> GetCardInstallmentsAsync(int cardId)
    {
        var conn = await GetConnectionAsync();
        return await conn.Table<CardInstallment>().Where(p => p.CreditCardId == cardId).ToListAsync();
    }

    public async Task DeleteCardAsync(CreditCard card)
    {
        var conn = await GetConnectionAsync();
        await conn.RunInTransactionAsync(c =>
        {
            c.Execute("DELETE FROM CardTransactions WHERE CreditCardId = ?", card.Id);
            c.Execute("DELETE FROM CardInstallments WHERE CreditCardId = ?", card.Id);
            c.Execute("UPDATE AccountMovements SET CreditCardId = 0, CardTransactionId = 0 WHERE CreditCardId = ?", card.Id);
            c.Delete(card);
        });
        RaiseChanged();
    }

    /// <summary>
    /// Guarda un movimiento de cuenta. Si es un pago de tarjeta confirmado, crea/actualiza
    /// el pago en la tarjeta; si deja de estar confirmado, lo elimina.
    /// </summary>
    public async Task SaveMovementAsync(AccountMovement m, Currency accountCurrency)
    {
        var conn = await GetConnectionAsync();
        await conn.RunInTransactionAsync(c =>
        {
            var needsCardTx = m.Type == MovementType.CardPayment && m.IsConfirmed && m.CreditCardId != 0;
            if (needsCardTx)
            {
                var tx = m.CardTransactionId != 0 ? c.Find<CardTransaction>(m.CardTransactionId) : null;
                tx ??= new CardTransaction();
                tx.CreditCardId = m.CreditCardId;
                tx.Date = m.Date;
                tx.Amount = m.Amount;
                tx.Currency = accountCurrency;
                tx.Type = TransactionType.Payment;
                tx.Description = string.IsNullOrWhiteSpace(m.Description) ? "Pago desde cuenta" : m.Description;
                if (tx.Id == 0) c.Insert(tx); else c.Update(tx);
                m.CardTransactionId = tx.Id;
            }
            else if (m.CardTransactionId != 0)
            {
                c.Delete<CardTransaction>(m.CardTransactionId);
                m.CardTransactionId = 0;
            }

            if (m.Id == 0) c.Insert(m); else c.Update(m);

            // Aporte, retiro o rendimiento de una inversión: mantener su registro en la inversión.
            var entryType = m.InvestmentId == 0 ? (InvestmentEntryType?)null : m.Type switch
            {
                MovementType.InvestmentContribution => InvestmentEntryType.Contribution,
                MovementType.InvestmentWithdrawal => InvestmentEntryType.Withdrawal,
                MovementType.Income => InvestmentEntryType.Distribution,
                _ => null
            };
            if (m.IsConfirmed && entryType is { } type)
            {
                var entry = m.InvestmentEntryId != 0 ? c.Find<InvestmentEntry>(m.InvestmentEntryId) : null;
                entry ??= new InvestmentEntry();
                entry.InvestmentId = m.InvestmentId;
                entry.Date = m.Date;
                entry.Type = type;
                entry.Amount = m.Amount;
                entry.Notes = m.Description;
                entry.MovementId = m.Id;
                if (entry.Id == 0) c.Insert(entry); else c.Update(entry);
                if (m.InvestmentEntryId != entry.Id)
                {
                    m.InvestmentEntryId = entry.Id;
                    c.Update(m);
                }
            }
            else if (m.InvestmentEntryId != 0)
            {
                c.Delete<InvestmentEntry>(m.InvestmentEntryId);
                m.InvestmentEntryId = 0;
                c.Update(m);
            }
        });
        RaiseChanged();
    }

    public async Task DeleteMovementAsync(AccountMovement m)
    {
        var conn = await GetConnectionAsync();
        await conn.RunInTransactionAsync(c =>
        {
            if (m.CardTransactionId != 0)
                c.Delete<CardTransaction>(m.CardTransactionId);
            if (m.InvestmentEntryId != 0)
                c.Delete<InvestmentEntry>(m.InvestmentEntryId);
            // Si era un abono a un préstamo, el abono deja de existir.
            c.Execute("DELETE FROM LoanPrepayments WHERE MovementId = ?", m.Id);
            c.Delete(m);
        });
        RaiseChanged();
    }

    public async Task<List<InvestmentEntry>> GetInvestmentEntriesAsync(int investmentId)
    {
        var conn = await GetConnectionAsync();
        return await conn.Table<InvestmentEntry>().Where(e => e.InvestmentId == investmentId).ToListAsync();
    }

    /// <summary>Elimina la inversión y su historial; los movimientos de cuenta se conservan (el dinero sí se movió).</summary>
    public async Task DeleteInvestmentAsync(Investment inv)
    {
        var conn = await GetConnectionAsync();
        await conn.RunInTransactionAsync(c =>
        {
            c.Execute("UPDATE AccountMovements SET InvestmentId = 0, InvestmentEntryId = 0 WHERE InvestmentId = ?", inv.Id);
            c.Execute("DELETE FROM InvestmentEntries WHERE InvestmentId = ?", inv.Id);
            c.Execute("UPDATE SavingsGoals SET InvestmentId = 0 WHERE InvestmentId = ?", inv.Id);
            c.Delete(inv);
        });
        RaiseChanged();
    }

    public async Task DeleteAccountAsync(SavingsAccount account)
    {
        var conn = await GetConnectionAsync();
        await conn.RunInTransactionAsync(c =>
        {
            var cardTxIds = c.Query<AccountMovement>("SELECT * FROM AccountMovements WHERE AccountId = ? AND CardTransactionId <> 0", account.Id)
                .Select(m => m.CardTransactionId).ToList();
            foreach (var id in cardTxIds)
                c.Delete<CardTransaction>(id);
            c.Execute("UPDATE InvestmentEntries SET MovementId = 0 WHERE MovementId IN (SELECT Id FROM AccountMovements WHERE AccountId = ?)", account.Id);
            c.Execute("DELETE FROM AccountMovements WHERE AccountId = ?", account.Id);
            c.Execute("UPDATE AccountMovements SET ToAccountId = 0 WHERE ToAccountId = ?", account.Id);
            c.Execute("UPDATE SavingsGoals SET AccountId = 0 WHERE AccountId = ?", account.Id);
            c.Delete(account);
        });
        RaiseChanged();
    }

    // ------------------------------------------------------------ Abonos a préstamos

    public async Task<List<LoanPrepayment>> GetLoanPrepaymentsAsync(int? loanId = null)
    {
        var conn = await GetConnectionAsync();
        return loanId is { } id
            ? await conn.Table<LoanPrepayment>().Where(p => p.LoanId == id).ToListAsync()
            : await conn.Table<LoanPrepayment>().ToListAsync();
    }

    /// <summary>
    /// Registra un abono a capital: el gasto en la cuenta (categoría "Préstamos" si existe) y el abono del préstamo,
    /// en una sola transacción.
    /// </summary>
    public async Task RegisterLoanPrepaymentAsync(Loan loan, LoanPrepayment prepayment)
    {
        var conn = await GetConnectionAsync();
        var category = await conn.Table<Category>().Where(c => c.Name == "Préstamos" && c.Kind == CategoryKind.Expense).FirstOrDefaultAsync();
        await conn.RunInTransactionAsync(c =>
        {
            var movement = new AccountMovement
            {
                AccountId = prepayment.AccountId,
                Type = MovementType.Expense,
                Date = prepayment.Date,
                Amount = prepayment.Amount,
                CategoryId = category?.Id ?? 0,
                Description = $"Abono a capital · {loan.Name}",
                IsConfirmed = true,
                // Pago de préstamo (para reportes); sin OccurrenceDate: no cuenta como cuota pagada.
                RecurringKind = RecurringKind.Loan,
                RecurringId = loan.Id
            };
            c.Insert(movement);
            prepayment.LoanId = loan.Id;
            prepayment.MovementId = movement.Id;
            c.Insert(prepayment);
        });
        RaiseChanged();
    }

    /// <summary>Anula un abono: elimina el abono y su movimiento (el dinero vuelve a la cuenta).</summary>
    public async Task DeleteLoanPrepaymentAsync(LoanPrepayment prepayment)
    {
        var conn = await GetConnectionAsync();
        await conn.RunInTransactionAsync(c =>
        {
            if (prepayment.MovementId != 0)
                c.Delete<AccountMovement>(prepayment.MovementId);
            c.Delete(prepayment);
        });
        RaiseChanged();
    }

    public async Task DeleteDebtAsync(Debt debt)
    {
        var conn = await GetConnectionAsync();
        await conn.RunInTransactionAsync(c =>
        {
            c.Execute("UPDATE AccountMovements SET DebtId = 0 WHERE DebtId = ?", debt.Id);
            c.Execute("DELETE FROM SkippedOccurrences WHERE Kind = ? AND ItemId = ?", (int)RecurringKind.Debt, debt.Id);
            c.Delete(debt);
        });
        RaiseChanged();
    }

    public async Task<int> CountAccountUsageAsync(int accountId)
    {
        var conn = await GetConnectionAsync();
        return await conn.Table<AccountMovement>().CountAsync(m => m.AccountId == accountId || m.ToAccountId == accountId);
    }

    /// <summary>Cuántos registros dependen de un banco (cuentas, tarjetas, préstamos).</summary>
    public async Task<int> CountBankUsageAsync(int bankId)
    {
        var conn = await GetConnectionAsync();
        return await conn.Table<SavingsAccount>().CountAsync(a => a.BankId == bankId)
             + await conn.Table<CreditCard>().CountAsync(c => c.BankId == bankId)
             + await conn.Table<Loan>().CountAsync(l => l.BankId == bankId);
    }

    /// <summary>Elimina una categoría, sus subcategorías y quita la referencia en los registros.</summary>
    public async Task DeleteCategoryAsync(Category cat)
    {
        var conn = await GetConnectionAsync();
        await conn.RunInTransactionAsync(c =>
        {
            var ids = c.Query<Category>("SELECT * FROM Categories WHERE ParentId = ?", cat.Id).Select(x => x.Id).Append(cat.Id).ToList();
            foreach (var id in ids)
            {
                c.Execute("UPDATE AccountMovements SET CategoryId = 0 WHERE CategoryId = ?", id);
                c.Execute("UPDATE Incomes SET CategoryId = 0 WHERE CategoryId = ?", id);
                c.Execute("UPDATE RecurringExpenses SET CategoryId = 0 WHERE CategoryId = ?", id);
                c.Execute("UPDATE CardTransactions SET CategoryId = 0 WHERE CategoryId = ?", id);
                c.Execute("DELETE FROM Budgets WHERE CategoryId = ?", id);
                c.Delete<Category>(id);
            }
        });
        RaiseChanged();
    }

    /// <summary>Agrega feriados del año indicado que aún no existan (por fecha).</summary>
    public async Task<int> AddDefaultHolidaysAsync(int year)
    {
        var conn = await GetConnectionAsync();
        var existing = (await conn.Table<Holiday>().ToListAsync()).Select(h => h.Date.Date).ToHashSet();
        var toAdd = HolidayGenerator.DominicanRepublic(year).Where(h => !existing.Contains(h.Date)).ToList();
        if (toAdd.Count > 0)
            await conn.InsertAllAsync(toAdd);
        RaiseChanged();
        return toAdd.Count;
    }

    public async Task<Dictionary<int, string>> GetBankNamesAsync() =>
        (await GetAllAsync<Bank>()).ToDictionary(b => b.Id, b => b.Name);

    /// <summary>Nombre completo de cada categoría ("Carro › Gasolina").</summary>
    public async Task<Dictionary<int, string>> GetCategoryNamesAsync()
    {
        var cats = await GetAllAsync<Category>();
        var byId = cats.ToDictionary(c => c.Id);
        return cats.ToDictionary(c => c.Id,
            c => c.ParentId != 0 && byId.TryGetValue(c.ParentId, out var p) ? $"{p.Name} › {c.Name}" : c.Name);
    }
}

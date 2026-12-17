using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace ClothingStoreSimulation
{
    // ==========================================
    // 1. ІНТЕРФЕЙСИ ТА КОНТРАКТИ (3-тя робота)
    // ==========================================
    public interface ILogger
    {
        void LogInfo(string message);
        void LogWarning(string message);
        void LogError(string message, Exception? ex = null);
    }

    public interface IStoreDataLoader
    {
        List<ClothingItem> LoadCatalog(string filePath);
        List<Customer> LoadCustomers(string filePath);
    }

    public interface IReceiptWriter
    {
        void SaveReceipt(string filePath, Customer customer, IReadOnlyList<ClothingItem> items, decimal totalAmount, string paymentMethod);
    }

    public interface IPaymentProcessor
    {
        bool ProcessPayment(Customer customer, decimal amount, string paymentMethod);
    }

    public interface IServiceContainer : IDisposable
    {
        void RegisterSingleton<TService, TImplementation>() where TImplementation : class, TService;
        void RegisterSingleton<TService>(TService instance) where TService : class;
        void RegisterSingleton<TService>(Func<IServiceContainer, TService> factory) where TService : class;
        TService Resolve<TService>() where TService : class;
        void RegisterSingleton<TImplementation>() where TImplementation : class;
    }

    // ==========================================
    // 2. ПРОСТИЙ DI-КОНТЕЙНЕР (БЕЗ ЗОВНІШНІХ ПАКЕТІВ)
    // ==========================================
    public sealed class SimpleServiceContainer : IServiceContainer
    {
        private sealed class ServiceDescriptor
        {
            public Type ServiceType { get; init; } = null!;
            public Type? ImplementationType { get; init; }
            public Func<IServiceContainer, object>? Factory { get; init; }
            public object? Instance { get; set; }
        }

        private readonly Dictionary<Type, ServiceDescriptor> _descriptors = new Dictionary<Type, ServiceDescriptor>();
        private bool _disposed;

        public SimpleServiceContainer()
        {
        }

        public void RegisterSingleton<TService, TImplementation>() where TImplementation : class, TService
        {
            _descriptors[typeof(TService)] = new ServiceDescriptor
            {
                ServiceType = typeof(TService),
                ImplementationType = typeof(TImplementation)
            };
        }

        public void RegisterSingleton<TService>(TService instance) where TService : class
        {
            if (instance == null) throw new ArgumentNullException(nameof(instance));

            _descriptors[typeof(TService)] = new ServiceDescriptor
            {
                ServiceType = typeof(TService),
                Instance = instance
            };
        }

        public void RegisterSingleton<TService>(Func<IServiceContainer, TService> factory) where TService : class
        {
            if (factory == null) throw new ArgumentNullException(nameof(factory));

            _descriptors[typeof(TService)] = new ServiceDescriptor
            {
                ServiceType = typeof(TService),
                Factory = container => factory(container)
            };
        }

        public TService Resolve<TService>() where TService : class
        {
            return (TService)Resolve(typeof(TService));
        }

        private object Resolve(Type serviceType)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(SimpleServiceContainer));
            }

            if (!_descriptors.TryGetValue(serviceType, out ServiceDescriptor? descriptor))
            {
                if (!serviceType.IsAbstract && !serviceType.IsInterface)
                {
                    return CreateInstance(serviceType);
                }

                throw new InvalidOperationException($"Сервіс типу '{serviceType.Name}' не зареєстровано у DI-контейнері.");
            }

            if (descriptor.Instance != null)
            {
                return descriptor.Instance;
            }

            object created = descriptor.Factory != null
                ? descriptor.Factory(this)
                : CreateInstance(descriptor.ImplementationType ?? serviceType);

            descriptor.Instance = created;
            return created;
        }

        private object CreateInstance(Type implementationType)
        {
            ConstructorInfo[] constructors = implementationType.GetConstructors();
            if (constructors.Length == 0)
            {
                return Activator.CreateInstance(implementationType)
                    ?? throw new InvalidOperationException($"Не вдалося створити екземпляр '{implementationType.Name}'.");
            }

            ConstructorInfo ctor = constructors
                .OrderByDescending(c => c.GetParameters().Length)
                .First();

            ParameterInfo[] parameters = ctor.GetParameters();
            object[] args = new object[parameters.Length];

            for (int i = 0; i < parameters.Length; i++)
            {
                args[i] = Resolve(parameters[i].ParameterType);
            }

            return ctor.Invoke(args);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            foreach (ServiceDescriptor descriptor in _descriptors.Values)
            {
                if (descriptor.Instance is IDisposable disposable && !ReferenceEquals(descriptor.Instance, this))
                {
                    disposable.Dispose();
                }
            }

            _descriptors.Clear();
        }

        void IServiceContainer.RegisterSingleton<TService, TImplementation>()
        {
            throw new NotImplementedException();
        }

        void IServiceContainer.RegisterSingleton<TService>(TService instance)
        {
            throw new NotImplementedException();
        }

        void IServiceContainer.RegisterSingleton<TService>(Func<IServiceContainer, TService> factory)
        {
            throw new NotImplementedException();
        }

        TService IServiceContainer.Resolve<TService>()
        {
            throw new NotImplementedException();
        }

        void IServiceContainer.RegisterSingleton<TImplementation>()
        {
            throw new NotImplementedException();
        }

        void IDisposable.Dispose()
        {
            throw new NotImplementedException();
        }
    }

    // ==========================================
    // 3. РЕАЛІЗАЦІЇ ЛОГУВАННЯ, ФАЙЛІВ ТА ОПЛАТИ
    // ==========================================
    public class FileLogger : ILogger
    {
        private readonly string _logFilePath;
        private readonly object _lock = new object();

        public FileLogger(string logFilePath = "store.log")
        {
            _logFilePath = logFilePath;
        }

        private void WriteEntry(string level, string message, Exception? ex = null)
        {
            try
            {
                string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {message}";
                if (ex != null)
                {
                    line += $" | Exception: {ex.Message}";
                }

                lock (_lock)
                {
                    File.AppendAllText(_logFilePath, line + Environment.NewLine);
                }
            }
            catch
            {
                // Не допускаємо падіння програми через проблему запису логу
            }
        }

        public void LogInfo(string message) => WriteEntry("INFO", message);
        public void LogWarning(string message) => WriteEntry("WARN", message);
        public void LogError(string message, Exception? ex = null) => WriteEntry("ERROR", message, ex);
    }

    public class ConsoleAndFileLogger : ILogger
    {
        private readonly FileLogger _fileLogger;

        public ConsoleAndFileLogger(FileLogger fileLogger)
        {
            _fileLogger = fileLogger ?? throw new ArgumentNullException(nameof(fileLogger));
        }

        public void LogInfo(string message)
        {
            Console.WriteLine("[INFO] " + message);
            _fileLogger.LogInfo(message);
        }

        public void LogWarning(string message)
        {
            Console.WriteLine("[WARN] " + message);
            _fileLogger.LogWarning(message);
        }

        public void LogError(string message, Exception? ex = null)
        {
            Console.WriteLine("[ERROR] " + message);
            _fileLogger.LogError(message, ex);
        }
    }

    public class FileStoreDataLoader : IStoreDataLoader
    {
        private readonly ILogger _logger;

        public FileStoreDataLoader(ILogger logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public List<ClothingItem> LoadCatalog(string filePath)
        {
            var items = new List<ClothingItem>();

            try
            {
                if (!File.Exists(filePath))
                {
                    _logger.LogWarning($"Файл каталогу '{filePath}' не знайдено. Створюється файл за замовчуванням.");
                    CreateDefaultCatalogFile(filePath);
                }

                string[] lines = File.ReadAllLines(filePath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#"))
                    {
                        continue;
                    }

                    try
                    {
                        ClothingItem parsed = ParseClothingLine(line);
                        items.Add(parsed);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning($"Пропущено некоректний рядок #{i + 1} у '{filePath}': '{line}' ({ex.Message})");
                    }
                }

                _logger.LogInfo($"Завантажено {items.Count} товарів із файлу '{filePath}'.");
            }
            catch (Exception ex)
            {
                _logger.LogError($"Помилка під час читання каталогу з '{filePath}'.", ex);
                throw;
            }

            return items;
        }

        public List<Customer> LoadCustomers(string filePath)
        {
            var customers = new List<Customer>();

            try
            {
                if (!File.Exists(filePath))
                {
                    _logger.LogWarning($"Файл покупців '{filePath}' не знайдено. Створюється файл за замовчуванням.");
                    CreateDefaultCustomersFile(filePath);
                }

                string[] lines = File.ReadAllLines(filePath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#"))
                    {
                        continue;
                    }

                    string[] parts = line.Split('|');
                    if (parts.Length < 2)
                    {
                        _logger.LogWarning($"Некоректний формат покупця у рядку #{i + 1}: '{line}'");
                        continue;
                    }

                    string name = parts[0].Trim();
                    if (!decimal.TryParse(parts[1].Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal balance))
                    {
                        _logger.LogWarning($"Некоректний баланс у рядку #{i + 1}: '{line}'");
                        continue;
                    }

                    try
                    {
                        customers.Add(new Customer(name, balance));
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning($"Помилка створення покупця у рядку #{i + 1}: {ex.Message}");
                    }
                }

                _logger.LogInfo($"Завантажено {customers.Count} покупців із файлу '{filePath}'.");
            }
            catch (Exception ex)
            {
                _logger.LogError($"Помилка під час читання покупців з '{filePath}'.", ex);
                throw;
            }

            return customers;
        }

        public static ClothingItem ParseClothingLine(string line)
        {
            string[] parts = line.Split('|');
            if (parts.Length < 5)
            {
                throw new FormatException("Очікується 5 полів, розділених '|'.");
            }

            string type = parts[0].Trim();
            string name = parts[1].Trim();
            if (!decimal.TryParse(parts[2].Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out decimal price))
            {
                throw new FormatException("Некоректна ціна.");
            }
            string size = parts[3].Trim();
            string extra = parts[4].Trim();

            return type.ToLowerInvariant() switch
            {
                "jacket" => new Jacket(name, price, size, bool.Parse(extra)),
                "tshirt" => new TShirt(name, price, size, extra),
                "shoes" => new Shoes(name, price, size, int.Parse(extra, CultureInfo.InvariantCulture)),
                "pants" => new Pants(name, price, size, extra),
                _ => throw new ArgumentException($"Невідомий тип товару: '{type}'.")
            };
        }

        private static void CreateDefaultCatalogFile(string filePath)
        {
            string[] defaultLines =
            {
                "# Формат: Тип|Назва|БазоваЦіна|Розмір|ДодатковийПараметр",
                "Jacket|Зимова куртка Parka|3500.00|L|true",
                "TShirt|Базова біла футболка|450.00|M|Білий",
                "Shoes|Кросівки спортивні|2200.00|Універсальний|42",
                "Pants|Джинси прямі|1400.00|M|Regular Fit"
            };
            File.WriteAllLines(filePath, defaultLines);
        }

        private static void CreateDefaultCustomersFile(string filePath)
        {
            string[] defaultLines =
            {
                "# Формат: Ім'я|Баланс",
                "Дмитро|8000.00",
                "Олег|3000.00"
            };
            File.WriteAllLines(filePath, defaultLines);
        }
    }

    public class FileReceiptWriter : IReceiptWriter
    {
        private readonly ILogger _logger;

        public FileReceiptWriter(ILogger logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public void SaveReceipt(string filePath, Customer customer, IReadOnlyList<ClothingItem> items, decimal totalAmount, string paymentMethod)
        {
            if (customer == null) throw new ArgumentNullException(nameof(customer));
            if (items == null) throw new ArgumentNullException(nameof(items));

            try
            {
                var lines = new List<string>
                {
                    "==========================================",
                    $"ЧЕК ЗАМОВЛЕННЯ | Дата: {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
                    $"Покупець: {customer.Name} | Залишок балансу: {customer.Balance} грн",
                    $"Спосіб оплати: {paymentMethod}",
                    "Товари:"
                };

                foreach (ClothingItem item in items)
                {
                    lines.Add($" - [{item.GetCategory()}] {item.Name} (Розмір: {item.Size}) — {item.CalculatePrice()} грн");
                }

                lines.Add($"РАЗОМ ДО СПЛАТИ: {totalAmount} грн");
                lines.Add("==========================================");
                lines.Add(string.Empty);

                File.AppendAllLines(filePath, lines);
                _logger.LogInfo($"Чек для покупця '{customer.Name}' збережено у файл '{filePath}'.");
            }
            catch (Exception ex)
            {
                _logger.LogError($"Не вдалося записати чек у файл '{filePath}'.", ex);
                throw;
            }
        }
    }

    public class StorePaymentProcessor : IPaymentProcessor
    {
        private readonly ILogger _logger;

        public StorePaymentProcessor(ILogger logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public bool ProcessPayment(Customer customer, decimal amount, string paymentMethod)
        {
            if (customer == null)
            {
                _logger.LogWarning("Спроба провести оплату для null-покупця.");
                return false;
            }

            if (amount <= 0)
            {
                _logger.LogWarning($"Некоректна сума замовлення: {amount} грн.");
                return false;
            }

            if (paymentMethod == "Готівкою при отриманні")
            {
                _logger.LogInfo($"Оформлено замовлення готівкою для '{customer.Name}' на суму {amount} грн.");
                return true;
            }

            if (paymentMethod == "Банківською карткою онлайн")
            {
                bool paid = customer.TryPay(amount);
                if (paid)
                {
                    _logger.LogInfo($"Списано {amount} грн з балансу '{customer.Name}'. Залишок: {customer.Balance} грн.");
                }
                else
                {
                    _logger.LogWarning($"Недостатньо коштів у '{customer.Name}' (баланс: {customer.Balance} грн) для оплати {amount} грн.");
                }
                return paid;
            }

            _logger.LogWarning($"Невідомий спосіб оплати: '{paymentMethod}'.");
            return false;
        }
    }

    // ==========================================
    // 4. БАЗОВІ ТА ПОХІДНІ КЛАСИ ТОВАРІВ (З 2-Ї ЛАБИ)
    // ==========================================
    public abstract class ClothingItem
    {
        private string _name = string.Empty;
        private decimal _price;
        private string _size = "Універсальний";

        public string Name
        {
            get { return _name; }
            protected set
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    throw new ArgumentException("Назва товару не може бути порожньою.");
                }
                _name = value;
            }
        }

        public decimal Price
        {
            get { return _price; }
            protected set
            {
                if (value < 0)
                {
                    throw new ArgumentException("Ціна товару не може бути від'ємною.");
                }
                _price = value;
            }
        }

        public string Size
        {
            get { return _size; }
            protected set
            {
                _size = string.IsNullOrWhiteSpace(value) ? "Універсальний" : value;
            }
        }

        protected ClothingItem(string name, decimal price, string size)
        {
            Name = name;
            Price = price;
            Size = size;
        }

        public abstract string GetCategory();

        public virtual decimal CalculatePrice()
        {
            return Price;
        }

        public virtual void DisplayInfo()
        {
            Console.WriteLine("Категорія: " + GetCategory() +
                              " | Назва: " + Name +
                              " | Базова ціна: " + Price + " грн" +
                              " | Ціна зі змінами: " + CalculatePrice() + " грн" +
                              " | Розмір: " + Size);
        }
    }

    public class Jacket : ClothingItem
    {
        public bool IsWaterproof { get; private set; }

        public Jacket(string name, decimal price, string size, bool isWaterproof)
            : base(name, price, size)
        {
            IsWaterproof = isWaterproof;
        }

        public override string GetCategory() => "Верхній одяг";

        public override decimal CalculatePrice()
        {
            if (IsWaterproof)
            {
                return Math.Round(Price * 1.10m, 2);
            }
            return Price;
        }

        public override void DisplayInfo()
        {
            base.DisplayInfo();
            string waterproofText = IsWaterproof ? "Так" : "Ні";
            Console.WriteLine("   -> Куртка | Водонепроникна: " + waterproofText);
        }
    }

    public class TShirt : ClothingItem
    {
        private string _color = "Не вказано";

        public string Color
        {
            get { return _color; }
            private set
            {
                _color = string.IsNullOrWhiteSpace(value) ? "Не вказано" : value;
            }
        }

        public TShirt(string name, decimal price, string size, string color)
            : base(name, price, size)
        {
            Color = color;
        }

        public override string GetCategory() => "Футболки";

        public override decimal CalculatePrice()
        {
            return Math.Round(Price * 0.95m, 2);
        }

        public override void DisplayInfo()
        {
            base.DisplayInfo();
            Console.WriteLine("   -> Футболка | Колір: " + Color);
        }
    }

    public class Shoes : ClothingItem
    {
        private int _shoeSize;

        public int ShoeSize
        {
            get { return _shoeSize; }
            private set
            {
                if (value < 20 || value > 50)
                {
                    throw new ArgumentOutOfRangeException(nameof(ShoeSize), "Розмір взуття має бути від 20 до 50 EUR.");
                }
                _shoeSize = value;
            }
        }

        public Shoes(string name, decimal price, string size, int shoeSize)
            : base(name, price, size)
        {
            ShoeSize = shoeSize;
        }

        public override string GetCategory() => "Взуття";

        public override void DisplayInfo()
        {
            base.DisplayInfo();
            Console.WriteLine("   -> Взуття | Розмір (EUR): " + ShoeSize);
        }
    }

    public class Pants : ClothingItem
    {
        private string _fitType = "Класичний крій";

        public string FitType
        {
            get { return _fitType; }
            private set
            {
                _fitType = string.IsNullOrWhiteSpace(value) ? "Класичний крій" : value;
            }
        }

        public Pants(string name, decimal price, string size, string fitType)
            : base(name, price, size)
        {
            FitType = fitType;
        }

        public override string GetCategory() => "Штани";

        public override void DisplayInfo()
        {
            base.DisplayInfo();
            Console.WriteLine("   -> Штани | Крій: " + FitType);
        }
    }

    // ==========================================
    // 5. ПОКУПЕЦЬ, МАГАЗИН ТА КОШИК З DI І ЛОГУВАННЯМ
    // ==========================================
    public class Customer
    {
        private string _name = string.Empty;
        private decimal _balance;

        public string Name
        {
            get { return _name; }
            private set
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    throw new ArgumentException("Ім'я покупця не може бути порожнім.");
                }
                _name = value;
            }
        }

        public decimal Balance => _balance;

        public Customer(string name, decimal initialBalance)
        {
            Name = name;
            _balance = initialBalance >= 0 ? initialBalance : 0m;
        }

        public bool TryPay(decimal amount)
        {
            if (amount <= 0 || amount > _balance)
            {
                return false;
            }

            _balance -= amount;
            return true;
        }

        public void ShowCustomerInfo()
        {
            Console.WriteLine("Покупець: " + Name + " | Доступний баланс: " + _balance + " грн");
        }
    }

    public class Store
    {
        private readonly List<ClothingItem> _inventory = new List<ClothingItem>();
        private readonly ILogger _logger;

        public Store(ILogger logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public int InventoryCount => _inventory.Count;

        public void LoadInventory(IEnumerable<ClothingItem> items)
        {
            if (items == null) throw new ArgumentNullException(nameof(items));
            _inventory.Clear();
            foreach (ClothingItem item in items)
            {
                AddToInventory(item);
            }
        }

        public void AddToInventory(ClothingItem item)
        {
            if (item != null)
            {
                _inventory.Add(item);
                _logger.LogInfo($"До каталогу додано товар: '{item.Name}' ({item.GetCategory()}).");
            }
        }

        public void ShowCatalog()
        {
            Console.WriteLine("=== КАТАЛОГ МАГАЗИНУ ОДЯГУ ===");
            if (_inventory.Count == 0)
            {
                Console.WriteLine("Каталог порожній.");
                return;
            }

            for (int i = 0; i < _inventory.Count; i++)
            {
                Console.Write((i + 1) + ". ");
                _inventory[i].DisplayInfo();
                Console.WriteLine(new string('-', 35));
            }
        }

        public ClothingItem? GetItemFromCatalog(int index)
        {
            if (index >= 0 && index < _inventory.Count)
            {
                return _inventory[index];
            }
            return null;
        }
    }

    public class ShoppingCart
    {
        private readonly List<ClothingItem> _cartItems = new List<ClothingItem>();
        private readonly ILogger _logger;

        public ShoppingCart(ILogger logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public IReadOnlyList<ClothingItem> Items => _cartItems.AsReadOnly();

        public void AddToCart(ClothingItem? item)
        {
            if (item == null)
            {
                _logger.LogWarning("Спроба додати порожній (null) товар до кошика.");
                return;
            }
            _cartItems.Add(item);
            _logger.LogInfo($"Товар '{item.Name}' додано до кошика.");
            Console.WriteLine("Товар '" + item.Name + "' успішно додано до кошика!");
        }

        public void ShowCart()
        {
            Console.WriteLine("\n=== ВАШ КОШИК ===");
            if (_cartItems.Count == 0)
            {
                Console.WriteLine("Кошик порожній.");
                return;
            }

            foreach (ClothingItem item in _cartItems)
            {
                item.DisplayInfo();
                Console.WriteLine();
            }
            Console.WriteLine("Загальна сума до сплати: " + GetTotalSum() + " грн\n");
        }

        public int GetCount() => _cartItems.Count;

        public decimal GetTotalSum()
        {
            decimal sum = 0;
            foreach (ClothingItem item in _cartItems)
            {
                sum += item.CalculatePrice();
            }
            return sum;
        }

        public void ClearCart()
        {
            _cartItems.Clear();
            _logger.LogInfo("Кошик очищено.");
        }
    }

    // ==========================================
    // 6. ТОЧКА ВХОДУ ТА КОНФІГУРАЦІЯ DI
    // ==========================================
    class Program
    {
        private const string CatalogFile = "catalog.txt";
        private const string CustomersFile = "customers.txt";
        private const string ReceiptsFile = "receipts.txt";
        private const string LogFile = "store.log";

        static void Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            using IServiceContainer container = new SimpleServiceContainer();
            var fileLogger = new FileLogger(LogFile);
            var consoleAndFileLogger = new ConsoleAndFileLogger(fileLogger);

            container.RegisterSingleton(fileLogger);
            container.RegisterSingleton(consoleAndFileLogger);
            container.RegisterSingleton<ILogger>(c => c.Resolve<ConsoleAndFileLogger>());
            container.RegisterSingleton<IStoreDataLoader, FileStoreDataLoader>();
            container.RegisterSingleton<IReceiptWriter, FileReceiptWriter>();
            container.RegisterSingleton<IPaymentProcessor, StorePaymentProcessor>();
            container.RegisterSingleton<Store>();
            container.RegisterSingleton<ShoppingCart>();

            ILogger logger = container.Resolve<ILogger>();
            IStoreDataLoader dataLoader = container.Resolve<IStoreDataLoader>();
            IReceiptWriter receiptWriter = container.Resolve<IReceiptWriter>();
            IPaymentProcessor paymentProcessor = container.Resolve<IPaymentProcessor>();
            Store store = container.Resolve<Store>();
            ShoppingCart cart = container.Resolve<ShoppingCart>();

            logger.LogInfo("Запуск симуляції магазину одягу (Лабораторна робота №3).");

            List<Customer> customers;
            try
            {
                store.LoadInventory(dataLoader.LoadCatalog(CatalogFile));
                customers = dataLoader.LoadCustomers(CustomersFile);
            }
            catch (Exception ex)
            {
                logger.LogError("Критична помилка ініціалізації даних із файлів.", ex);
                return;
            }

            if (customers.Count == 0)
            {
                logger.LogWarning("Список покупців порожній. Створюється резервний покупець.");
                customers.Add(new Customer("Гість", 5000m));
            }

            Customer currentCustomer = customers[0];
            bool isRunning = true;

            while (isRunning)
            {
                try
                {
                    Console.WriteLine("\nПоточний покупець: " + currentCustomer.Name + " (Баланс: " + currentCustomer.Balance + " грн)");
                    Console.WriteLine("=== ГОЛОВНЕ МЕНЮ ===");
                    Console.WriteLine("1. Змінити покупця");
                    Console.WriteLine("2. Переглянути каталог товарів");
                    Console.WriteLine("3. Додати товар до кошика");
                    Console.WriteLine("4. Переглянути кошик та суму");
                    Console.WriteLine("5. Оформити замовлення (Оплата + запис чеку у файл)");
                    Console.WriteLine("6. Перезавантажити каталог і покупців з файлів");
                    Console.WriteLine("7. Вихід");
                    Console.Write("Ваш вибір (1-7): ");

                    string? choice = Console.ReadLine();

                    switch (choice)
                    {
                        case "1":
                            Console.Clear();
                            Console.WriteLine("Оберіть покупця:");
                            for (int i = 0; i < customers.Count; i++)
                            {
                                Console.WriteLine($"{i + 1}. {customers[i].Name} ({customers[i].Balance} грн)");
                            }
                            Console.Write($"Ваш вибір (1-{customers.Count}): ");
                            if (int.TryParse(Console.ReadLine(), out int custIdx) && custIdx >= 1 && custIdx <= customers.Count)
                            {
                                currentCustomer = customers[custIdx - 1];
                                logger.LogInfo($"Активного покупця змінено на '{currentCustomer.Name}'.");
                                Console.WriteLine("Активний покупець: " + currentCustomer.Name);
                            }
                            else
                            {
                                logger.LogWarning("Невірний вибір покупця у меню.");
                                Console.WriteLine("Невірний вибір, покупець не змінений.");
                            }
                            break;

                        case "2":
                            Console.Clear();
                            store.ShowCatalog();
                            break;

                        case "3":
                            Console.Clear();
                            store.ShowCatalog();
                            Console.Write("Введіть номер товару, який хочете купити: ");
                            if (int.TryParse(Console.ReadLine(), out int itemIndex))
                            {
                                ClothingItem? selectedItem = store.GetItemFromCatalog(itemIndex - 1);
                                if (selectedItem != null)
                                {
                                    cart.AddToCart(selectedItem);
                                }
                                else
                                {
                                    logger.LogWarning($"Користувач ввів неіснуючий номер товару: {itemIndex}.");
                                    Console.WriteLine("Товар з таким номером не знайдено!");
                                }
                            }
                            else
                            {
                                logger.LogWarning("Користувач ввів некоректне число при виборі товару.");
                                Console.WriteLine("Будь ласка, введіть коректне число!");
                            }
                            break;

                        case "4":
                            Console.Clear();
                            currentCustomer.ShowCustomerInfo();
                            cart.ShowCart();
                            break;

                        case "5":
                            Console.Clear();
                            if (cart.GetCount() == 0)
                            {
                                Console.WriteLine("Ваш кошик порожній! Спочатку додайте товари до кошика.");
                                break;
                            }

                            currentCustomer.ShowCustomerInfo();
                            cart.ShowCart();
                            Console.WriteLine("Оберіть спосіб оплати:");
                            Console.WriteLine("1. Готівкою при отриманні");
                            Console.WriteLine("2. Банківською карткою онлайн (списання з балансу)");
                            Console.Write("Ваш вибір (1-2): ");

                            string? paymentChoice = Console.ReadLine();
                            string paymentMethod = paymentChoice switch
                            {
                                "1" => "Готівкою при отриманні",
                                "2" => "Банківською карткою онлайн",
                                _ => string.Empty
                            };

                            if (string.IsNullOrEmpty(paymentMethod))
                            {
                                logger.LogWarning("Невірний вибір способу оплати.");
                                Console.WriteLine("Невірний вибір способу оплати. Замовлення скасовано.");
                                break;
                            }

                            decimal total = cart.GetTotalSum();
                            var purchasedItems = new List<ClothingItem>(cart.Items);

                            if (paymentProcessor.ProcessPayment(currentCustomer, total, paymentMethod))
                            {
                                Console.WriteLine("\nШановний(-а) " + currentCustomer.Name + ", ваше замовлення на суму " + total + " грн успішно оформлене!");
                                Console.WriteLine("Спосіб оплати: " + paymentMethod);
                                if (paymentMethod == "Банківською карткою онлайн")
                                {
                                    Console.WriteLine("Залишок на балансі: " + currentCustomer.Balance + " грн.");
                                }

                                receiptWriter.SaveReceipt(ReceiptsFile, currentCustomer, purchasedItems, total, paymentMethod);
                                Console.WriteLine("Чек збережено у файл: " + ReceiptsFile);
                                cart.ClearCart();
                            }
                            else
                            {
                                Console.WriteLine("\nНедостатньо коштів на балансі або помилка оплати! Замовлення не проведено.");
                            }
                            break;

                        case "6":
                            Console.Clear();
                            store.LoadInventory(dataLoader.LoadCatalog(CatalogFile));
                            customers = dataLoader.LoadCustomers(CustomersFile);
                            if (customers.Count > 0)
                            {
                                currentCustomer = customers[0];
                            }
                            Console.WriteLine("Дані успішно перезавантажено з файлів.");
                            break;

                        case "7":
                            isRunning = false;
                            logger.LogInfo("Завершення роботи програми.");
                            Console.WriteLine("Дякуємо, що скористалися симуляцією магазину! До побачення.");
                            break;

                        default:
                            Console.WriteLine("Невірний вибір. Спробуйте ще раз (від 1 до 7).");
                            break;
                    }
                }
                catch (Exception ex)
                {
                    logger.LogError("Неочікувана помилка під час виконання дії у меню.", ex);
                    Console.WriteLine("Сталася помилка: " + ex.Message);
                }
            }
        }
    }
}
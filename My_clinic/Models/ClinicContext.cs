using Microsoft.EntityFrameworkCore;

namespace My_clinic.Models
{
    public partial class ClinicContext : DbContext
    {
        public ClinicContext() { }

        public ClinicContext(DbContextOptions<ClinicContext> options) : base(options) { }

        public DbSet<Info> Infos { get; set; }
        public DbSet<Treatment> Treatments { get; set; }
        public DbSet<CurrentTreat> CurrentTreats { get; set; }
        public DbSet<List1> List1s { get; set; }
        public DbSet<List2> List2s { get; set; }
        public DbSet<List3> List3s { get; set; }
        public DbSet<List4> List4s { get; set; }
        public DbSet<List5> List5s { get; set; }
        // قوائم أسعار إضافية: تقويم الأسنان والفكين / معالجة لثوية / إعادة تأهيل فك كامل
        // الجداول تُنشأ تلقائياً عند الحاجة (Helpers/CatalogSchemaHelper)
        public DbSet<List6> List6s { get; set; }
        public DbSet<List7> List7s { get; set; }
        public DbSet<List8> List8s { get; set; }
        public DbSet<User> Users { get; set; }
        // مصاريف العيادة، والجدول يُنشأ تلقائياً عند الحاجة (Helpers/ExpenseSchemaHelper)
        public DbSet<Expense> Expenses { get; set; }

        public virtual DbSet<PatientFile> PatientFiles { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Info>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.ToTable("info");

                entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
                entity.Property(e => e.Fname).HasColumnName("fname");
                entity.Property(e => e.Midname).HasColumnName("midname");
                entity.Property(e => e.Lastname).HasColumnName("lastname");
                entity.Property(e => e.Age).HasColumnName("age");
                entity.Property(e => e.Gender).HasColumnName("gender"); // إضافة تكوين العمود الجديد
                entity.Property(e => e.Mobile).HasColumnName("mobile");
                entity.Property(e => e.Linephone).HasColumnName("linephone");
                entity.Property(e => e.Address).HasColumnName("address");
                entity.Property(e => e.HealthSt).HasColumnName("health_st");
                entity.Property(e => e.VisitDate).HasColumnName("visit_date");
                entity.Property(e => e.NextVisit).HasColumnName("next_visit").HasMaxLength(20);
                entity.Property(e => e.Cycle).HasColumnName("cycle");
            });

            modelBuilder.Entity<Treatment>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.ToTable("Treatment");

                entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
                entity.Property(e => e.Pid).HasColumnName("pid");
                entity.Property(e => e.Tooth).HasColumnName("tooth");
                entity.Property(e => e.Price).HasColumnName("price");
                entity.Property(e => e.Treatment1).HasColumnName("treatment");
                entity.Property(e => e.TreatmentCode).HasColumnName("TreatmentCode");
                entity.Property(e => e.TreatDate).HasColumnName("treat_date");
                entity.Property(e => e.Cycle).HasColumnName("cycle");
            });

            modelBuilder.Entity<CurrentTreat>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.ToTable("current_treat");

                entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
                entity.Property(e => e.Pid).HasColumnName("pid");
                entity.Property(e => e.TreatDate).HasColumnName("treat_date");
                entity.Property(e => e.ToothNumber).HasColumnName("tooth_number");
                entity.Property(e => e.CurrentTreat1).HasColumnName("current_treat");
                entity.Property(e => e.PaidAmount).HasColumnName("paid_amount");
                entity.Property(e => e.Cycle).HasColumnName("cycle");
                // الموعد القادم المحدد مع الجلسة؛ يُضاف عند التشغيل عبر PatientSchemaHelper
                entity.Property(e => e.NextVisit).HasColumnName("next_visit").HasMaxLength(20);
            });

            modelBuilder.Entity<List1>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.ToTable("list1");
                entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
                entity.Property(e => e.Name).HasColumnName("name");
                entity.Property(e => e.NameEn).HasColumnName("name_en").HasMaxLength(100);
                entity.Property(e => e.Price).HasColumnName("price");
                entity.Property(e => e.TreatmentCode).HasColumnName("TreatmentCode");
            });

            modelBuilder.Entity<List2>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.ToTable("list2");
                entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
                entity.Property(e => e.Name).HasColumnName("name");
                entity.Property(e => e.NameEn).HasColumnName("name_en").HasMaxLength(100);
                entity.Property(e => e.Price).HasColumnName("price");
                entity.Property(e => e.TreatmentCode).HasColumnName("TreatmentCode");
            });

            modelBuilder.Entity<List3>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.ToTable("list3");
                entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
                entity.Property(e => e.Name).HasColumnName("name");
                entity.Property(e => e.NameEn).HasColumnName("name_en").HasMaxLength(100);
                entity.Property(e => e.Price).HasColumnName("price");
                entity.Property(e => e.TreatmentCode).HasColumnName("TreatmentCode");
            });

            modelBuilder.Entity<List4>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.ToTable("list4");
                entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
                entity.Property(e => e.Name).HasColumnName("name");
                entity.Property(e => e.NameEn).HasColumnName("name_en").HasMaxLength(100);
                entity.Property(e => e.Price).HasColumnName("price");
                entity.Property(e => e.TreatmentCode).HasColumnName("TreatmentCode");
            });

            modelBuilder.Entity<List5>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.ToTable("list5");
                entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
                entity.Property(e => e.Name).HasColumnName("name");
                entity.Property(e => e.NameEn).HasColumnName("name_en").HasMaxLength(100);
                entity.Property(e => e.Price).HasColumnName("price");
                entity.Property(e => e.TreatmentCode).HasColumnName("TreatmentCode");
            });

            modelBuilder.Entity<List6>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.ToTable("list6");
                entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
                entity.Property(e => e.Name).HasColumnName("name");
                entity.Property(e => e.NameEn).HasColumnName("name_en").HasMaxLength(100);
                entity.Property(e => e.Price).HasColumnName("price");
                entity.Property(e => e.TreatmentCode).HasColumnName("TreatmentCode");
            });

            modelBuilder.Entity<List7>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.ToTable("list7");
                entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
                entity.Property(e => e.Name).HasColumnName("name");
                entity.Property(e => e.NameEn).HasColumnName("name_en").HasMaxLength(100);
                entity.Property(e => e.Price).HasColumnName("price");
                entity.Property(e => e.TreatmentCode).HasColumnName("TreatmentCode");
            });

            modelBuilder.Entity<List8>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.ToTable("list8");
                entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
                entity.Property(e => e.Name).HasColumnName("name");
                entity.Property(e => e.NameEn).HasColumnName("name_en").HasMaxLength(100);
                entity.Property(e => e.Price).HasColumnName("price");
                entity.Property(e => e.TreatmentCode).HasColumnName("TreatmentCode");
            });

            modelBuilder.Entity<User>(entity =>
            {
                entity.HasNoKey();
                entity.ToTable("users");
                entity.Property(e => e.Username).HasColumnName("username");
                entity.Property(e => e.Password1).HasColumnName("password1");
            });

            modelBuilder.Entity<Expense>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.ToTable("expenses");
                entity.Property(e => e.Id).HasColumnName("id").ValueGeneratedOnAdd();
                entity.Property(e => e.ExpenseDate).HasColumnName("expense_date").HasMaxLength(20);
                entity.Property(e => e.Category).HasColumnName("category").HasMaxLength(50);
                entity.Property(e => e.Description).HasColumnName("description").HasMaxLength(300);
                entity.Property(e => e.Amount).HasColumnName("amount").HasColumnType("decimal(18,2)");
                entity.Property(e => e.Pid).HasColumnName("pid");
            });
        }
    }
}
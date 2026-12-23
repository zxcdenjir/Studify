using Studify.Data;
using Studify.Services;

namespace Studify.Tests;

public class TerminologyServiceTests
{
    private static TerminologyService Create(TerminologyMode mode)
    {
        var state = new ApplicationState();
        state.Load(true, mode);
        return new TerminologyService(state);
    }

    [Fact]
    public void GroupsMode_LeavesTextUnchanged()
    {
        var service = Create(TerminologyMode.GroupsTeachers);
        const string source = "Учебные группы: преподаватель назначил задание группе, студент отправил работу.";

        Assert.Equal(source, service.S(source));
        Assert.Equal("Группа", service.S("Группа"));
        Assert.False(service.IsSchoolMode);
    }

    [Theory]
    [InlineData("Учебные группы", "Учебные классы")]
    [InlineData("Группа не назначена — укажите вашу группу.", "Класс не назначен — укажите ваш класс.")]
    [InlineData("Отметьте группы, которым доступен предмет. Нужно выбрать хотя бы одну группу.", "Отметьте классы, которым доступен предмет. Нужно выбрать хотя бы один класс.")]
    [InlineData("Группа «10А» создана.", "Класс «10А» создан.")]
    [InlineData("Нельзя удалить группу «10А»: в ней есть студентов: 5.", "Нельзя удалить класс «10А»: в нём есть учеников: 5.")]
    [InlineData("Группа нужна только студенту: он видит задания своей группы.", "Класс нужен только ученику: он видит задания своего класса.")]
    [InlineData("Преподаватель-владелец видит предмет и его темы.", "Учитель-владелец видит предмет и его темы.")]
    [InlineData("Студенты без группы", "Ученики без класса")]
    [InlineData("Создайте первую группу, чтобы назначать студентов.", "Создайте первый класс, чтобы назначать учеников.")]
    [InlineData("Начните вводить номер группы и выберите её из списка.", "Начните вводить номер класса и выберите его из списка.")]
    [InlineData("В назначенных группах пока нет студентов — сдач не будет.", "В назначенных классах пока нет учеников — сдач не будет.")]
    [InlineData("Попросите администратора указать её в вашем профиле.", "Попросите администратора указать его в вашем профиле.")]
    [InlineData("Не удалось удалить группу. Возможно, она уже используется.", "Не удалось удалить класс. Возможно, он уже используется.")]
    [InlineData("2 группы", "2 класса")]
    [InlineData("5 групп", "5 классов")]
    [InlineData("21 группа", "21 класс")]
    [InlineData("Все группы", "Все классы")]
    [InlineData("Студенты увидят комментарий преподавателя.", "Ученики увидят комментарий учителя.")]
    [InlineData("Все созданные студенты будут привязаны к этой группе.", "Все созданные ученики будут привязаны к этому классу.")]
    public void SchoolMode_TranslatesPhrasesAndDeclensions(string source, string expected)
    {
        var service = Create(TerminologyMode.ClassesTeachers);

        Assert.Equal(expected, service.S(source));
        Assert.True(service.IsSchoolMode);
        // Повторный вызов не должен менять уже переведённый текст.
        Assert.Equal(expected, service.S(expected));
    }

    [Fact]
    public void RoleLabels_UseModeTerms()
    {
        var groups = Create(TerminologyMode.GroupsTeachers);
        var school = Create(TerminologyMode.ClassesTeachers);

        Assert.Equal("Преподаватель", groups.RoleLabel(ApplicationRoles.Teacher));
        Assert.Equal("Учитель", school.RoleLabel(ApplicationRoles.Teacher));
        Assert.Equal("Ученик", school.RoleLabel(ApplicationRoles.Student));
        Assert.Equal("Администратор", school.RoleLabel(ApplicationRoles.Administrator));
    }

    [Fact]
    public void PluralHelpers_RespectMode()
    {
        var groups = Create(TerminologyMode.GroupsTeachers);
        var school = Create(TerminologyMode.ClassesTeachers);

        Assert.Equal("группа", groups.GroupPlural(1));
        Assert.Equal("группы", groups.GroupPlural(2));
        Assert.Equal("групп", groups.GroupPlural(5));
        Assert.Equal("класс", school.GroupPlural(1));
        Assert.Equal("класса", school.GroupPlural(2));
        Assert.Equal("классов", school.GroupPlural(5));
        Assert.Equal("учитель", school.TeacherPlural(1));
        Assert.Equal("учителя", school.TeacherPlural(2));
        Assert.Equal("учеников", school.StudentPlural(5));
    }
}

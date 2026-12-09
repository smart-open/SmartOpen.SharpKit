using System;
using System.Collections.Generic;
using Xunit;
using System.ComponentModel;
using KaiWu.Toolkit.Base;

namespace KaiWu.Toolkit.Tests
{
public class BaseClassTests
{
    #region ObservableObject

    private class SampleModel : ObservableObject
    {
        private string _name = "";
        private int _count;
        private string _upper = "";

        public string Name
        {
            get => _name;
            set => SetProperty(ref _name, value);
        }

        public int Count
        {
            get => _count;
            set
            {
                if (SetProperty(ref _count, value))
                    OnPropertyChanged(nameof(UpperBound)); // 计算属性联动
            }
        }

        // 计算属性：依赖 Count，需手动触发通知
        public int UpperBound => _count * 2;

        public string Upper
        {
            get => _upper;
            set => SetProperty(ref _upper, value, "CustomName"); // 自定义通知名
        }
    }

    [Fact]
    public void ObservableObject_SetProperty_RaisesEventWithPropertyName()
    {
        var model = new SampleModel();
        var received = new List<string?>();
        model.PropertyChanged += (_, e) => received.Add(e.PropertyName);

        model.Name = "设备甲";

        Assert.Equal(new string?[] { nameof(SampleModel.Name) }, received);
    }

    [Fact]
    public void ObservableObject_SameValue_DoesNotRaiseEvent()
    {
        var model = new SampleModel { Name = "甲" };
        var raised = false;
        model.PropertyChanged += (sender, e) => raised = true;

        model.Name = "甲"; // 相同值，不应触发通知

        Assert.False(raised);
    }

    [Fact]
    public void ObservableObject_ComputedProperty_ChainsNotification()
    {
        var model = new SampleModel();
        var received = new List<string?>();
        model.PropertyChanged += (_, e) => received.Add(e.PropertyName);

        model.Count = 5;

        Assert.Equal(new string?[] { nameof(SampleModel.Count), nameof(SampleModel.UpperBound) }, received);
        Assert.Equal(10, model.UpperBound);
    }

    [Fact]
    public void ObservableObject_ExplicitPropertyName_UsesGivenName()
    {
        var model = new SampleModel();
        var received = new List<string?>();
        model.PropertyChanged += (_, e) => received.Add(e.PropertyName);

        model.Upper = "x";

        Assert.Equal(new string?[] { "CustomName" }, received);
    }

    [Fact]
    public void ObservableObject_IsINotifyPropertyChanged()
        => Assert.True(typeof(INotifyPropertyChanged).IsAssignableFrom(typeof(SampleModel)));

    #endregion

    #region PagedQuery

    [Fact]
    public void PagedQuery_Defaults()
    {
        var query = new PagedQuery();
        Assert.Equal(1, query.PageIndex);
        Assert.Equal(20, query.PageSize);
        Assert.Equal(0, query.Skip);
        Assert.Equal(20, query.Take);
    }

    [Theory]
    [InlineData(0, 1)]     // 非法页码修正为 1
    [InlineData(-5, 1)]
    [InlineData(3, 3)]
    public void PagedQuery_PageIndexClamped(int input, int expected)
        => Assert.Equal(expected, new PagedQuery { PageIndex = input }.PageIndex);

    [Theory]
    [InlineData(0, 1)]      // 非法页大小修正为 1
    [InlineData(-1, 1)]
    [InlineData(50, 50)]
    [InlineData(1001, 1000)] // 超上限修正
    public void PagedQuery_PageSizeClamped(int input, int expected)
        => Assert.Equal(expected, new PagedQuery { PageSize = input }.PageSize);

    [Fact]
    public void PagedQuery_SkipTake_CalculateOffset()
    {
        var query = new PagedQuery { PageIndex = 4, PageSize = 25 };
        Assert.Equal(75, query.Skip);
        Assert.Equal(25, query.Take);
    }

    [Fact]
    public void PagedQuery_Navigation()
    {
        var query = new PagedQuery { PageIndex = 2, PageSize = 10 };
        query.NextPage();
        Assert.Equal(3, query.PageIndex);
        query.PreviousPage();
        Assert.Equal(2, query.PageIndex);

        query.Reset();
        Assert.Equal(1, query.PageIndex);

        query.PreviousPage(); // 已在第 1 页，保持不变
        Assert.Equal(1, query.PageIndex);
    }

    #endregion

    #region PagedResult<T>

    [Fact]
    public void PagedResult_TotalPagesAndFlags()
    {
        var result = new PagedResult<string>
        {
            Items = new[] { "a", "b" },
            TotalCount = 45,
            PageIndex = 3,
            PageSize = 20
        };

        Assert.Equal(3, result.TotalPages);  // 45 条 / 20 = 2.25 → 3 页
        Assert.True(result.HasPrevious);
        Assert.False(result.HasNext);
        Assert.Equal(2, result.Items.Count);
    }

    [Fact]
    public void PagedResult_EmptyResult_StillOnePage()
    {
        var result = new PagedResult<string> { TotalCount = 0 };
        Assert.Equal(1, result.TotalPages);
        Assert.False(result.HasNext);
        Assert.False(result.HasPrevious);
        Assert.Empty(result.Items); // Items 不为 null
    }

    [Fact]
    public void PagedResult_Create_UsesQueryMetadata()
    {
        var query = new PagedQuery { PageIndex = 2, PageSize = 10 };
        var result = PagedResult<int>.Create(new[] { 1, 2 }, 35, query);

        Assert.Equal(2, result.PageIndex);
        Assert.Equal(10, result.PageSize);
        Assert.Equal(35, result.TotalCount);
        Assert.Equal(4, result.TotalPages);
        Assert.True(result.HasNext);
    }

    [Fact]
    public void PagedResult_EmptyFactory()
    {
        Assert.Empty(PagedResult<int>.Empty().Items);
        Assert.Equal(0, PagedResult<int>.Empty().TotalCount);

        var query = new PagedQuery { PageIndex = 5, PageSize = 8 };
        var empty = PagedResult<int>.Empty(query);
        Assert.Equal(5, empty.PageIndex);
        Assert.Equal(8, empty.PageSize);
    }

    [Fact]
    public void PagedResult_CanBeInheritedByDto()
    {
        var result = new DevicePageResult { TotalCount = 100, PageIndex = 2, PageSize = 30 };
        Assert.Equal(4, result.TotalPages);
        Assert.True(result.HasNext);
        Assert.Equal("Devices", result.Source);
    }

    private class DevicePageResult : PagedResult<DeviceDto>
    {
        public string Source { get; set; } = "Devices";
    }

    private class DeviceDto
    {
        public string Name { get; set; } = "";
    }

    #endregion
}
}
